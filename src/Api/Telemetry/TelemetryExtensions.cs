using System;
using System.Reflection;
using System.Threading.Tasks;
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
/// <para>
/// Metrics are always collected. The Prometheus endpoint at <see cref="MetricsPath"/> is
/// opt-in through <c>Telemetry:MetricsPort</c>: missing or negative disables it, <c>0</c>
/// serves it on every port (local development only), and a positive value serves it only
/// on that local port. That port then answers nothing but <see cref="MetricsPath"/>, so
/// it never becomes a second entry point to the API.
/// </para>
/// <para>
/// Traces and an OTLP copy of the metrics are exported only when the standard
/// <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> (or the per-signal <c>..._TRACES_ENDPOINT</c> /
/// <c>..._METRICS_ENDPOINT</c>) setting points at a collector.
/// </para>
/// </remarks>
public static class TelemetryExtensions
{
    /// <summary>
    /// Default <c>service.name</c> resource attribute; <c>OTEL_SERVICE_NAME</c> overrides it.
    /// </summary>
    public const string DefaultServiceName = "planthor-backend";

    /// <summary>Path of the Prometheus scrape endpoint.</summary>
    public const string MetricsPath = "/metrics";

    /// <summary>
    /// Configuration key of the port that serves <see cref="MetricsPath"/>
    /// (missing or negative: disabled, <c>0</c>: every port).
    /// </summary>
    public const string MetricsPortKey = "Telemetry:MetricsPort";

    private const string HealthPath = "/v1/healthz";
    private const string OtlpEndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";

    /// <summary>Telemetry registration on the web application builder.</summary>
    /// <param name="builder">The web application builder to configure.</param>
    extension(WebApplicationBuilder builder)
    {
        /// <summary>
        /// Adds OpenTelemetry metrics (ASP.NET Core, HttpClient, .NET runtime) with a
        /// Prometheus exporter, and OTLP tracing/metrics export when a collector endpoint
        /// is configured.
        /// </summary>
        /// <returns>The same builder for chaining.</returns>
        /// <exception cref="ArgumentNullException">
        /// The builder is <see langword="null"/>.
        /// </exception>
        public WebApplicationBuilder AddPlanthorTelemetry()
        {
            ArgumentNullException.ThrowIfNull(builder);

            var configuration = builder.Configuration;
            var serviceName = configuration["OTEL_SERVICE_NAME"] is { Length: > 0 } name
                ? name
                : DefaultServiceName;
            var otlpTraces = IsSet(configuration, OtlpEndpointKey)
                || IsSet(configuration, "OTEL_EXPORTER_OTLP_TRACES_ENDPOINT");
            var otlpMetrics = IsSet(configuration, OtlpEndpointKey)
                || IsSet(configuration, "OTEL_EXPORTER_OTLP_METRICS_ENDPOINT");

            var telemetry = builder.Services.AddOpenTelemetry()
                .ConfigureResource(resource => resource.AddService(
                    serviceName,
                    serviceVersion: GetServiceVersion()))
                .WithMetrics(metrics =>
                {
                    metrics
                        .AddAspNetCoreInstrumentation()
                        .AddHttpClientInstrumentation()
                        .AddRuntimeInstrumentation()
                        .AddPrometheusExporter();

                    if (otlpMetrics)
                    {
                        metrics.AddOtlpExporter();
                    }
                });

            if (otlpTraces)
            {
                telemetry.WithTracing(tracing => tracing
                    .AddAspNetCoreInstrumentation(options =>
                        options.Filter = context => !IsInfrastructurePath(context.Request.Path))
                    .AddHttpClientInstrumentation()
                    .AddOtlpExporter());
            }

            return builder;
        }
    }

    /// <summary>Telemetry endpoints on the built web application.</summary>
    /// <param name="app">The application to add the endpoint to.</param>
    extension(WebApplication app)
    {
        /// <summary>
        /// Serves the Prometheus scrape endpoint according to <c>Telemetry:MetricsPort</c>.
        /// Call it before HTTP logging so scrapes are not logged.
        /// </summary>
        /// <returns>The same application for chaining.</returns>
        /// <exception cref="ArgumentNullException">
        /// The app is <see langword="null"/>.
        /// </exception>
        public WebApplication UsePlanthorMetricsEndpoint()
        {
            ArgumentNullException.ThrowIfNull(app);

            var metricsPort = app.Configuration.GetValue<int?>(MetricsPortKey) ?? -1;
            if (metricsPort < 0)
            {
                return app;
            }

            if (metricsPort > 0)
            {
                // The dedicated port serves metrics only; every other path there is a 404.
                // The local port is used, not the Host header: a client could send
                // "Host: x:<port>" through the ingress, but cannot pick the arrival port.
                app.Use((context, next) =>
                {
                    if (context.Connection.LocalPort == metricsPort
                        && context.Request.Path != MetricsPath)
                    {
                        context.Response.StatusCode = StatusCodes.Status404NotFound;
                        return Task.CompletedTask;
                    }

                    return next(context);
                });
            }

            app.UseOpenTelemetryPrometheusScrapingEndpoint(context =>
                context.Request.Path == MetricsPath
                && (metricsPort == 0 || context.Connection.LocalPort == metricsPort));

            return app;
        }
    }

    private static bool IsSet(IConfiguration configuration, string key) =>
        !string.IsNullOrWhiteSpace(configuration[key]);

    // "1.0.0+<commit>" when the SDK stamps the source revision; assembly version otherwise.
    private static string? GetServiceVersion()
    {
        var assembly = typeof(TelemetryExtensions).Assembly;
        return assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion
            ?? assembly.GetName().Version?.ToString();
    }

    private static bool IsInfrastructurePath(PathString path) =>
        path.StartsWithSegments(HealthPath, StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments(MetricsPath, StringComparison.OrdinalIgnoreCase);
}
