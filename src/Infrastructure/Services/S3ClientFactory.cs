using System;
using Amazon.Runtime;
using Amazon.S3;
using Microsoft.Extensions.Configuration;

namespace Infrastructure.Services;

/// <summary>
/// Builds an <see cref="IAmazonS3"/> client for S3-compatible storage from the
/// <c>Storage:S3</c> configuration section.
/// </summary>
public static class S3ClientFactory
{
    /// <summary>
    /// Creates the S3 client.
    /// </summary>
    /// <param name="configuration">The application configuration.</param>
    /// <returns>A configured <see cref="IAmazonS3"/> instance.</returns>
    public static IAmazonS3 Create(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var serviceUrl = GetRequired(configuration, "Storage:S3:ServiceUrl");
        var accessKey = GetRequired(configuration, "Storage:S3:AccessKey");
        var secretKey = GetRequired(configuration, "Storage:S3:SecretKey");
        var region = configuration["Storage:S3:Region"];
        var forcePathStyle = configuration.GetValue("Storage:S3:ForcePathStyle", true);

        var config = new AmazonS3Config
        {
            ServiceURL = serviceUrl,
            AuthenticationRegion = string.IsNullOrWhiteSpace(region) ? "us-east-1" : region,
            // MinIO and most self-hosted S3 servers expect bucket-in-path addressing.
            ForcePathStyle = forcePathStyle,
            // Only send/validate flexible checksums when an operation requires them;
            // keeps compatibility with S3-compatible servers that lag behind AWS.
            RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
            ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
        };

        return new AmazonS3Client(new BasicAWSCredentials(accessKey, secretKey), config);
    }

    internal static string GetRequired(IConfiguration configuration, string key)
    {
        var value = configuration[key];
        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException($"{key} is not configured.")
            : value;
    }
}
