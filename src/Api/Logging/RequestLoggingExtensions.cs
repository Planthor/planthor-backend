using System;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using Serilog.Events;

namespace Api.Logging;

/// <summary>
/// Configures request logging so that secrets and personal data stay out of the logs.
/// </summary>
/// <remarks>
/// Query strings carry the Strava OAuth <c>code</c> and the webhook verify token, and
/// bodies carry member data. Outside Development only the method, path, status code and
/// duration of a request are logged.
/// </remarks>
public static class RequestLoggingExtensions
{
    private const int BodyLogLimit = 4096;

    /// <summary>Log level rules on the Serilog configuration.</summary>
    /// <param name="configuration">The Serilog configuration to extend.</param>
    extension(LoggerConfiguration configuration)
    {
        /// <summary>
        /// Silences the framework's own request messages: they contain the full request URL
        /// or redirect target, including the query string.
        /// </summary>
        /// <returns>The same configuration for chaining.</returns>
        /// <exception cref="ArgumentNullException">
        /// The configuration is <see langword="null"/>.
        /// </exception>
        public LoggerConfiguration SilenceFrameworkRequestLogs()
        {
            ArgumentNullException.ThrowIfNull(configuration);

            return configuration
                .MinimumLevel.Override(
                    "Microsoft.AspNetCore.Hosting.Diagnostics", LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.AspNetCore.Mvc", LogEventLevel.Warning);
        }
    }

    /// <summary>Request logging registration on the web application builder.</summary>
    /// <param name="builder">The web application builder to configure.</param>
    extension(WebApplicationBuilder builder)
    {
        /// <summary>
        /// Adds HTTP logging: everything including bodies in Development, only the method,
        /// path, status code and duration in every other environment.
        /// </summary>
        /// <returns>The same builder for chaining.</returns>
        /// <exception cref="ArgumentNullException">
        /// The builder is <see langword="null"/>.
        /// </exception>
        public WebApplicationBuilder AddPlanthorRequestLogging()
        {
            ArgumentNullException.ThrowIfNull(builder);

            var isDevelopment = builder.Environment.IsDevelopment();
            builder.Services.AddHttpLogging(logging =>
            {
                if (isDevelopment)
                {
                    logging.LoggingFields = HttpLoggingFields.All;
                    logging.RequestBodyLogLimit = BodyLogLimit;
                    logging.ResponseBodyLogLimit = BodyLogLimit;
                    return;
                }

                logging.LoggingFields = HttpLoggingFields.RequestMethod
                    | HttpLoggingFields.RequestPath
                    | HttpLoggingFields.ResponseStatusCode
                    | HttpLoggingFields.Duration;
                logging.CombineLogs = true;
            });

            return builder;
        }
    }
}
