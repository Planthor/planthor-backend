using System;
using System.Threading;
using System.Threading.Tasks;
using Application.Members.Commands.Update;
using Domain.Members;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Xunit;

namespace Api.Tests.Features.Members;

public class UpdateMemberAvatarConcurrencyTests(CustomWebApplicationFactory<Program> factory)
    : IClassFixture<CustomWebApplicationFactory<Program>>
{
    private const string AvatarPath = "https://cdn.planthor.test/avatar.jpg";

    [Fact]
    public async Task UpdateAvatar_WhenConnectionIsAddedAfterMemberWasRead_KeepsBothChanges()
    {
        // Arrange
        var memberId = await CreateMemberAsync();

        // The avatar job reads the member before the identity job saves its connection. The
        // handler gets this same, by then outdated, instance from the change tracker.
        await using var avatarScope = factory.Services.CreateAsyncScope();
        var avatarRepository = avatarScope.ServiceProvider.GetRequiredService<IMemberRepository>();
        Assert.NotNull(await avatarRepository.GetByIdAsync(memberId, CancellationToken.None));

        await ConnectFacebookAsync(memberId);

        // Act
        await avatarScope.ServiceProvider.GetRequiredService<ISender>()
            .Send(new UpdateMemberAvatarCommand(memberId, AvatarPath), CancellationToken.None);

        // Assert
        await using var assertScope = factory.Services.CreateAsyncScope();
        var member = await assertScope.ServiceProvider.GetRequiredService<IMemberRepository>()
            .GetByIdAsync(memberId, CancellationToken.None);
        Assert.NotNull(member);
        Assert.Equal(AvatarPath, member.PathAvatar);
        Assert.Contains(member.ExternalConnections, connection =>
            connection.Provider == ExternalProvider.Facebook &&
            connection.ExternalUserId == "facebook-user");
    }

    private async Task<Guid> CreateMemberAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IMemberRepository>();
        var clock = scope.ServiceProvider.GetRequiredService<IClock>();
        var member = Member.Create(
            $"avatar-{Guid.NewGuid():N}", "Test", "", "User", "", "UTC", false, clock);
        await repository.AddAsync(member, CancellationToken.None);
        await repository.SaveChangesAsync(CancellationToken.None);
        return member.Id;
    }

    private async Task ConnectFacebookAsync(Guid memberId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IMemberRepository>();
        var clock = scope.ServiceProvider.GetRequiredService<IClock>();
        var member = await repository.GetByIdAsync(memberId, CancellationToken.None);
        Assert.NotNull(member);
        member.ConnectExternalProvider(
            ExternalProvider.Facebook,
            ExternalConnectionType.Identity,
            "facebook-user",
            [],
            clock);
        await repository.SaveChangesAsync(CancellationToken.None);
    }
}
