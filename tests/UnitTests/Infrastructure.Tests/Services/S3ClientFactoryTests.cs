using System;
using System.Collections.Generic;
using Amazon.Runtime;
using Amazon.S3;
using Infrastructure.Services;
using Microsoft.Extensions.Configuration;

namespace Infrastructure.Tests.Services;

public sealed class S3ClientFactoryTests
{
    private const string ServiceUrl = "http://minio.minio.svc.cluster.local:9000";

    [Fact]
    public void Create_WithRequiredSettingsOnly_UsesS3CompatibleDefaults()
    {
        // Arrange
        var configuration = BuildConfiguration([]);

        // Act
        using var client = S3ClientFactory.Create(configuration);

        // Assert
        var config = Assert.IsType<AmazonS3Config>(client.Config);
        Assert.Equal(ServiceUrl, config.ServiceURL?.TrimEnd('/'));
        Assert.Equal("us-east-1", config.AuthenticationRegion);
        Assert.True(config.ForcePathStyle);
        Assert.Equal(
            RequestChecksumCalculation.WHEN_REQUIRED, config.RequestChecksumCalculation);
        Assert.Equal(
            ResponseChecksumValidation.WHEN_REQUIRED, config.ResponseChecksumValidation);
    }

    [Fact]
    public void Create_WithRegionAndPathStyle_UsesConfiguredValues()
    {
        // Arrange
        var configuration = BuildConfiguration(new()
        {
            ["Storage:S3:Region"] = "eu-central-1",
            ["Storage:S3:ForcePathStyle"] = "false",
        });

        // Act
        using var client = S3ClientFactory.Create(configuration);

        // Assert
        var config = Assert.IsType<AmazonS3Config>(client.Config);
        Assert.Equal("eu-central-1", config.AuthenticationRegion);
        Assert.False(config.ForcePathStyle);
    }

    [Theory]
    [InlineData("Storage:S3:ServiceUrl", null)]
    [InlineData("Storage:S3:AccessKey", "")]
    [InlineData("Storage:S3:SecretKey", "   ")]
    public void Create_WithoutRequiredSetting_ThrowsAndNamesTheSetting(string key, string? value)
    {
        // Arrange
        var configuration = BuildConfiguration(new() { [key] = value });

        // Act
        var exception = Assert.Throws<InvalidOperationException>(
            () => S3ClientFactory.Create(configuration));

        // Assert
        Assert.Contains(key, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_WithNullConfiguration_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => S3ClientFactory.Create(null!));
    }

    private static IConfiguration BuildConfiguration(Dictionary<string, string?> overrides)
    {
        var values = new Dictionary<string, string?>
        {
            ["Storage:S3:ServiceUrl"] = ServiceUrl,
            ["Storage:S3:AccessKey"] = "access",
            ["Storage:S3:SecretKey"] = "secret",
        };
        foreach (var (key, value) in overrides)
        {
            values[key] = value;
        }

        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }
}
