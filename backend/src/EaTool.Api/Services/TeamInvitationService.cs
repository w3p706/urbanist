using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services.Email;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services;

public sealed class TeamInvitationService(EaToolDbContext db, EmailOutboxService outbox)
{
    public async Task<(int Status, AdminInvitationDto? Invitation, string? Error)> CreateAsync(
        Guid inviterId, Guid teamId, CreateInvitationRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || !request.Email.Contains('@'))
        {
            return (400, null, "A valid email address is required.");
        }

        if (!TeamRoles.IsValid(request.Role))
        {
            return (400, null, $"Invalid role '{request.Role}'. Allowed values: {string.Join(", ", TeamRoles.Allowed)}.");
        }

        var team = await db.Teams.AsNoTracking().SingleOrDefaultAsync(t => t.Id == teamId, ct);
        if (team is null)
        {
            return (404, null, "Team not found.");
        }

        var inviter = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == inviterId, ct);
        if (inviter is null)
        {
            return (401, null, null);
        }

        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var existingUser = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Email == normalizedEmail, ct);
        if (existingUser is not null)
        {
            var alreadyMember = await db.TeamMembers.AnyAsync(
                m => m.TeamId == teamId && m.UserId == existingUser.Id, ct);
            if (alreadyMember)
            {
                return (409, null, $"User '{normalizedEmail}' is already a member of team '{team.Name}'.");
            }
        }

        var expiresInDays = Math.Clamp(request.ExpiresInDays ?? 7, 1, 30);
        var now = DateTime.UtcNow;
        var expiresAt = now.AddDays(expiresInDays);
        var rawToken = InvitationTokenHelper.GenerateRawToken();
        var tokenHash = InvitationTokenHelper.ComputeHash(rawToken);

        var invitation = new UserInvitation
        {
            Id = Guid.NewGuid(),
            TeamId = teamId,
            Email = normalizedEmail,
            Role = request.Role,
            TokenHash = tokenHash,
            InvitedByUserId = inviterId,
            ExpiresAt = expiresAt,
            CreatedAt = now
        };

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // Revoke any previous still-pending invitations for the same (team, email)
        var oldPending = await db.UserInvitations
            .Where(i => i.TeamId == teamId && i.Email == normalizedEmail && i.AcceptedAt == null && i.RevokedAt == null)
            .ToListAsync(ct);
        foreach (var old in oldPending)
        {
            old.RevokedAt = now;
        }

        db.UserInvitations.Add(invitation);
        outbox.EnqueueTeamInvitation(
            db,
            toEmail: normalizedEmail,
            teamName: team.Name,
            role: request.Role,
            invitedByDisplayName: inviter.DisplayName,
            rawToken: rawToken,
            expiresAtUtc: expiresAt);

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        outbox.NotifyWorker();

        return (201, ToDto(invitation, team.Name, now), null);
    }

    public static AdminInvitationDto ToDto(UserInvitation inv, string teamName, DateTime now)
    {
        var status = inv.AcceptedAt is not null
            ? "Accepted"
            : inv.RevokedAt is not null
                ? "Revoked"
                : inv.ExpiresAt <= now
                    ? "Expired"
                    : "Pending";

        return new AdminInvitationDto(
            inv.Id,
            inv.TeamId,
            teamName,
            inv.Email,
            inv.Role,
            inv.ExpiresAt,
            inv.AcceptedAt,
            inv.RevokedAt,
            inv.CreatedAt,
            status);
    }
}
