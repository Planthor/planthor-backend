using System;
using System.Threading;
using System.Threading.Tasks;
using Application.Shared;
using Domain.Members;
using NodaTime;

namespace Application.Members.Commands.Update;

/// <summary>
/// Handles the <see cref="UpdateMemberAvatarCommand"/> to update a member's avatar path.
/// </summary>
/// <param name="memberRepository">The repository used to fetch and update member data.</param>
/// <param name="clock">The system clock used for audit stamping.</param>
public sealed class UpdateMemberAvatarCommandHandler(
    IMemberRepository memberRepository,
    IClock clock) : ICommandHandler<UpdateMemberAvatarCommand>
{
    /// <summary>
    /// Processes the update of a member's avatar path.
    /// </summary>
    /// <param name="request">The command containing the member ID and new avatar path.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the completion of the update.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the specified member is not found.</exception>
    public Task Handle(UpdateMemberAvatarCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(memberRepository);

        return HandleAsync(request, cancellationToken);
    }

    private async Task HandleAsync(UpdateMemberAvatarCommand request, CancellationToken cancellationToken)
    {
        var member = await memberRepository.GetByIdAsync(request.MemberId, cancellationToken)
            ?? throw new InvalidOperationException($"Member with ID {request.MemberId} not found.");

        member.UpdateAvatar(request.AvatarPath, clock);

        // Saves the avatar only: SyncIdentityJob may add connections to the same member at the
        // same time, and saving the whole member would overwrite them.
        await memberRepository.SaveAvatarAsync(member, cancellationToken);
    }
}
