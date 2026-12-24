using System;
using Adapters.Strava.Configuration;
using Adapters.Strava.Persistence;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using NSubstitute;

namespace Adapters.Tests.Strava;

public sealed class StravaAdapterDatabaseNameTests
{
    private readonly IMongoClient _mongoClient = Substitute.For<IMongoClient>();

    [Fact]
    public void Constructor_WithoutOptions_UsesDefaultDatabase()
    {
        // Arrange
        var expected = "strava_activity_sync_adapter_db";

        // Act
        _ = new StravaAdapterDatabase(_mongoClient);

        // Assert
        _mongoClient.Received(1).GetDatabase(expected, Arg.Any<MongoDatabaseSettings>());
    }

    [Fact]
    public void Constructor_WithConfiguredDatabaseName_UsesThatDatabase()
    {
        // Arrange
        var options = CreateOptions("strava_activity_sync_adapter_db_staging");

        // Act
        _ = new StravaAdapterDatabase(_mongoClient, options);

        // Assert
        _mongoClient.Received(1).GetDatabase(
            "strava_activity_sync_adapter_db_staging",
            Arg.Any<MongoDatabaseSettings>());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_WithBlankDatabaseName_ThrowsArgumentException(string databaseName)
    {
        // Arrange
        var options = CreateOptions(databaseName);

        // Act
        var act = () => new StravaAdapterDatabase(_mongoClient, options);

        // Assert
        Assert.Throws<ArgumentException>(act);
    }

    [Fact]
    public void Constructor_WithNullOptions_ThrowsArgumentNullException()
    {
        // Arrange
        IOptions<StravaOptions> options = null!;

        // Act
        var act = () => new StravaAdapterDatabase(_mongoClient, options);

        // Assert
        Assert.Throws<ArgumentNullException>(act);
    }

    private static IOptions<StravaOptions> CreateOptions(string databaseName) =>
        Options.Create(new StravaOptions
        {
            BaseUrl = new Uri("https://www.strava.test"),
            DatabaseName = databaseName,
        });
}
