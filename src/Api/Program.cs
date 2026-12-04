using System;
using Adapters.Facebook;
using Adapters.Strava;
using Api.ExceptionHandling;
using Api.Filters;
using Api.Routing;
using Api.Telemetry;
using Application;
using Application.Interfaces;
using Infrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using NodaTime;
using Scalar.AspNetCore;
using Serilog;

Log.Logger = new LoggerConfiguration()
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .CreateLogger();

try
{
    Log.Information("Starting web application");
    var builder = WebApplication.CreateBuilder(args);

    // Infrastructure
    builder.Host.UseSerilog();

    builder.Services.AddSingleton<IClock>(SystemClock.Instance);

    builder.Services.AddPlanthorDbContext(
        builder.Configuration.GetConnectionString("PlanthorDbContext")
            ?? throw new InvalidOperationException("PlanthorDbContext is not set in the configuration file."),
        builder.Configuration);

    builder.Services.AddKeyedScoped<ISocialProfileAdapter, FacebookProfileAdapter>("FACEBOOK");
    builder.Services.AddStravaAdapter(builder.Configuration);
    builder.Services.AddScoped<MemberSessionFilter>();
    builder.Services.AddApplicationServices(builder.Configuration);

    var keycloakAuthority = builder.Configuration["Authentication:Keycloak:Authority"];
    if (string.IsNullOrWhiteSpace(keycloakAuthority))
    {
        throw new InvalidOperationException("Authentication:Keycloak:Authority is not configured.");
    }

    var keycloakAudience = builder.Configuration["Authentication:Keycloak:Audience"];
    if (string.IsNullOrWhiteSpace(keycloakAudience))
    {
        throw new InvalidOperationException("Authentication:Keycloak:Audience is not configured.");
    }

    builder.Services
        .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
        .AddJwtBearer(options =>
        {
            options.Authority = keycloakAuthority;
            options.Audience = keycloakAudience;
            options.RequireHttpsMetadata = builder.Configuration
                .GetValue("Authentication:Keycloak:RequireHttpsMetadata", !builder.Environment.IsDevelopment());

            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateLifetime = true,
            };
        });

    builder.Services.AddAuthorization();

    builder.Services.AddProblemDetails();
    builder.Services.AddExceptionHandler<ValidationExceptionHandler>();
    builder.Services.AddExceptionHandler<NotFoundExceptionHandler>();
    builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

    builder.Services.AddHealthChecks();
    builder.AddPlanthorTelemetry();

    builder.Services.AddControllers(options =>
    {
        options.Conventions.Add(new RouteTokenTransformerConvention(new SlugifyParameterTransformer()));
        options.Filters.Add<MemberSessionFilter>();
    });

    builder.Services.AddEndpointsApiExplorer();

    // OpenAPI + Scalar
    builder.Services.AddOpenApi();

    const int MaxLogLimit = 4096;
    builder.Services.AddHttpLogging(logging =>
    {
        logging.LoggingFields = HttpLoggingFields.All;
        logging.RequestBodyLogLimit = MaxLogLimit;
        logging.ResponseBodyLogLimit = MaxLogLimit;
    });

    var app = builder.Build();

    if (app.Environment.IsDevelopment())
    {
        // Serves the OpenAPI JSON document at /openapi/v1.json
        app.MapOpenApi();

        // Serves the Scalar UI at /scalar/v1
        app.MapScalarApiReference(options =>
        {
            options.Title = "Planthor API";
            options.Theme = ScalarTheme.DeepSpace;
            options.DefaultHttpClient = new(ScalarTarget.Swift, ScalarClient.HttpClient);
        });
    }

    app.UseExceptionHandler();
    app.UsePlanthorMetricsEndpoint(); // before HTTP logging: scrapes are not logged
    app.UseHttpLogging();
    app.UseAuthentication();
    app.UseAuthorization();

    app.MapHealthChecks("/v1/healthz").AllowAnonymous();
    app.MapControllers();

    Log.Information("The app started.");
    await app.RunAsync();
}
catch (InvalidOperationException ex)
{
    // Log detailed exception information for InvalidOperationException
    Log.Error(ex, "An unexpected operation occurred.");
    throw;
}
catch (AppDomainUnloadedException ex)
{
    Log.Fatal(ex, "The application domain was unloaded unexpectedly");
}
finally
{
    await Log.CloseAndFlushAsync();
}

/// <summary>
/// Make Program extensible for integration tests
/// </summary>
public partial class Program
{
    /// <summary>
    /// Initializes a new instance of the <see cref="Program"/> class.
    /// </summary>
    protected Program() { }
}
