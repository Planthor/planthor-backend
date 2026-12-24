using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Domain.Members;
using Infrastructure.Configurations;
using Infrastructure.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Infrastructure;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Infrastructure.Repositories;

/// <summary>
/// Repository implementation for managing <see cref="Member"/> entities, providing data access tailored to member-specific queries.
/// </summary>
public sealed class MemberRepository(PlanthorDbContext context) : BaseRepository<Member>(context), IMemberRepository
{
    /// <inheritdoc />
    public async Task<Member?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        return await Context.Members.FindAsync([id], cancellationToken);
    }

    /// <inheritdoc />
    public async Task<Member?> GetByIdentifyNameAsync(string identifyName, CancellationToken cancellationToken)
    {
        return await Context.Members.FirstOrDefaultAsync(m => m.IdentifyName == identifyName, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<Member?> GetByExternalIdentityAsync(string providerId, string externalUserId, CancellationToken cancellationToken)
    {
        var provider = ExternalProvider.FromId(providerId);
        return await Context.Members.FirstOrDefaultAsync(m => 
            m.ExternalConnections.Any(c => 
                c.Provider == provider && 
                c.Type == ExternalConnectionType.Identity && 
                c.ExternalUserId == externalUserId &&
                c.Status == ConnectionStatus.Active), cancellationToken);
    }

    /// <inheritdoc />
    public async Task<Member?> GetByActiveExternalConnectionAsync(
        string providerId,
        string connectionTypeId,
        string externalUserId,
        CancellationToken cancellationToken)
    {
        var provider = ExternalProvider.FromId(providerId);
        var connectionType = ExternalConnectionType.FromId(connectionTypeId);

        return await Context.Members.FirstOrDefaultAsync(member =>
            member.ExternalConnections.Any(connection =>
                connection.Provider == provider &&
                connection.Type == connectionType &&
                connection.ExternalUserId == externalUserId &&
                connection.Status == ConnectionStatus.Active),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task SaveAvatarAsync(Member member, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(member);

        return Core();

        async Task Core()
        {
            // The EF Core provider rewrites the owned collections (connections, plans) of every
            // modified member and has no ExecuteUpdate, so the fields are set with the driver.
            var update = Builders<BsonDocument>.Update
                .Set(nameof(Member.PathAvatar), member.PathAvatar)
                .Set(nameof(Member.LastUpdatedAt), member.LastUpdatedAt.ToDateTimeUtc())
                .Set(nameof(Member.LastUpdatedBy), ToBson(member.LastUpdatedBy));
            var result = await GetMemberDocuments().UpdateOneAsync(
                Builders<BsonDocument>.Filter.Eq("_id", ToBson(member.Id)),
                update,
                cancellationToken: cancellationToken);
            if (result.MatchedCount == 0)
            {
                throw new InvalidOperationException($"Member with ID {member.Id} not found.");
            }

            // Mark the fields as saved. Setting the entry to Unchanged instead would revert the
            // member to the values it was loaded with.
            var entry = Context.Entry(member);
            MarkSaved(entry.Property(m => m.PathAvatar));
            MarkSaved(entry.Property(m => m.LastUpdatedAt));
            MarkSaved(entry.Property(m => m.LastUpdatedBy));

            // Nothing left to write for the avatar: this publishes the domain events.
            await Context.SaveChangesAsync(cancellationToken);
        }
    }

    private static void MarkSaved<TProperty>(PropertyEntry<Member, TProperty> property)
    {
        property.OriginalValue = property.CurrentValue;
        property.IsModified = false;
    }

    private static BsonBinaryData ToBson(Guid value) => new(value, GuidRepresentation.Standard);

    private IMongoCollection<BsonDocument> GetMemberDocuments()
    {
        var options = Context.GetService<IDbContextOptions>().FindExtension<MongoOptionsExtension>();
        var client = options?.MongoClient
            ?? throw new InvalidOperationException("The context has no MongoDB client configured.");

        return client.GetDatabase(options.DatabaseName)
            .GetCollection<BsonDocument>(MemberConfiguration.CollectionName);
    }
}
