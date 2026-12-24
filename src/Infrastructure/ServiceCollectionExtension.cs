using System;
using Application.Shared;
using Domain.Members;
using Domain.Plans;
using Infrastructure.BackgroundJobClient;
using Infrastructure.BackgroundJobClient.Jobs;
using Infrastructure.Context;
using Infrastructure.Repositories;
using Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Quartz;

namespace Infrastructure;

/// <summary>
/// Provides extension methods for <see cref="IServiceCollection"/> to add Planthor DbContext.
/// </summary>
public static class ServiceCollectionExtension
{
    /// <summary>
    /// Adds and configures the Planthor DbContext.
    /// </summary>
    /// <param name="services">The <see cref="IServiceCollection"/> to add services to.</param>
    /// <param name="connectionString">The connection string of the database.</param>
    /// <param name="configuration">The application configuration.</param>
    /// <returns>The same service collection so that multiple calls can be chained.</returns>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <remarks>Scheduler initialization fails with an <see cref="InvalidOperationException"/> when the Quartz connection string is missing or blank.</remarks>
    public static IServiceCollection AddPlanthorDbContext(
        this IServiceCollection services,
        string connectionString,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(connectionString);
        ArgumentNullException.ThrowIfNull(configuration);

        var mongoClient = new MongoDB.Driver.MongoClient(connectionString);
        services.AddSingleton<MongoDB.Driver.IMongoClient>(mongoClient);

        var databaseName = GetPlanthorDatabaseName(configuration);
        services.AddDbContext<PlanthorDbContext>(options =>
        {
            options.UseMongoDB(mongoClient, databaseName);
        });

        // Register your specific aggregate repositories (Manual DI)
        services.AddScoped<IMemberRepository, MemberRepository>();
        services.AddScoped<IPlanRepository, PlanRepository>();
        services.AddScoped<IReadOnlyContext, ReadOnlyContext>();
        services.AddScoped<IBackgroundJobClient, QuartzBackgroundJobClient>();

        AddAvatarStorage(services, configuration);

        services.AddHttpClient<IKeycloakAdminClient, KeycloakAdminClient>();

        // Register Quartz.NET
        services.AddQuartz((q, serviceProvider) =>
        {
            // Resolve the final host configuration before the scheduler starts accepting work.
            var quartzConnectionString = serviceProvider.GetRequiredService<IConfiguration>()
                .GetConnectionString("Quartz");
            if (string.IsNullOrWhiteSpace(quartzConnectionString))
            {
                throw new InvalidOperationException(
                    "ConnectionStrings:Quartz is required. Configure it in appsettings or set the ConnectionStrings__Quartz environment variable.");
            }

            q.SchedulerId = "AUTO";
            q.UsePersistentStore(store =>
            {
                store.UseProperties = true;
                store.UsePostgres(quartzConnectionString);
                store.UseSystemTextJsonSerializer();
                store.UseClustering(cluster =>
                {
                    cluster.CheckinInterval = TimeSpan.FromSeconds(10);
                    cluster.CheckinMisfireThreshold = TimeSpan.FromSeconds(20);
                });
            });

            var downloadJobKey = new JobKey("DownloadAvatar");
            q.AddJob<DownloadAvatarJob>(opts => opts.WithIdentity(downloadJobKey).StoreDurably());
            
            var syncIdentityJobKey = new JobKey("SyncIdentity");
            q.AddJob<SyncIdentityJob>(opts => opts.WithIdentity(syncIdentityJobKey).StoreDurably());
        });

        services.AddQuartzHostedService(options =>
        {
            options.WaitForJobsToComplete = true;
        });

        return services;
    }

    /// <summary>
    /// Registers the avatar storage implementation selected by <c>Storage:Provider</c>.
    /// One provider per environment — no need to support multiple simultaneously.
    /// </summary>
    /// <summary>
    /// Resolves the MongoDB database of the Planthor context from <c>MongoDb:DatabaseName</c>.
    /// Lets environments that share a MongoDB cluster (staging and production) keep their
    /// data in separate databases.
    /// </summary>
    /// <param name="configuration">The application configuration.</param>
    /// <returns>The configured name, or <c>planthordb</c> when it is missing or blank.</returns>
    internal static string GetPlanthorDatabaseName(IConfiguration configuration)
    {
        var configured = configuration["MongoDb:DatabaseName"];
        return string.IsNullOrWhiteSpace(configured) ? DefaultDatabaseName : configured;
    }

    private const string DefaultDatabaseName = "planthordb";

    private static void AddAvatarStorage(IServiceCollection services, IConfiguration configuration)
    {
        var providerValue = configuration["Storage:Provider"];
        if (!Enum.TryParse<StorageProviderType>(providerValue, ignoreCase: true, out var provider))
        {
            throw new InvalidOperationException(
                $"Storage:Provider '{providerValue}' is not a valid value. Expected: {string.Join(", ", Enum.GetNames<StorageProviderType>())}.");
        }
        switch (provider)
        {
            case StorageProviderType.Google:
                services.AddScoped<IAvatarStorageService, GoogleCloudAvatarStorageService>();
                break;
            case StorageProviderType.Azure:
                services.AddScoped<IAvatarStorageService, AzureBlobAvatarStorageService>();
                break;
            case StorageProviderType.S3:
                services.AddSingleton(_ => S3ClientFactory.Create(configuration));
                services.AddScoped<IAvatarStorageService, S3AvatarStorageService>();
                break;
            default:
                throw new InvalidOperationException($"No IAvatarStorageService registered for provider '{provider}'.");
        }
    }
}
