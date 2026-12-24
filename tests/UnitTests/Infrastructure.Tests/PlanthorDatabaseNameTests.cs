using System.Collections.Generic;
using Microsoft.Extensions.Configuration;

namespace Infrastructure.Tests;

public sealed class PlanthorDatabaseNameTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void GetPlanthorDatabaseName_WithoutSetting_ReturnsDefault(string? configured)
    {
        // Arrange
        var configuration = BuildConfiguration(configured);

        // Act
        var name = ServiceCollectionExtension.GetPlanthorDatabaseName(configuration);

        // Assert
        Assert.Equal("planthordb", name);
    }

    [Fact]
    public void GetPlanthorDatabaseName_WithSetting_ReturnsConfiguredName()
    {
        // Arrange
        var configuration = BuildConfiguration("planthordb_staging");

        // Act
        var name = ServiceCollectionExtension.GetPlanthorDatabaseName(configuration);

        // Assert
        Assert.Equal("planthordb_staging", name);
    }

    private static IConfiguration BuildConfiguration(string? databaseName) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["MongoDb:DatabaseName"] = databaseName,
            })
            .Build();
}
