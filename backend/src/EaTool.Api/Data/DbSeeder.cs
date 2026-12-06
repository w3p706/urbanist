using EaTool.Api.Domain;
using EaTool.Api.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace EaTool.Api.Data;

public static class DbSeeder
{
    public static readonly Guid DefaultDemoTeamId = Guid.Parse("10000000-0000-4000-8000-000000000001");
    public static readonly Guid SystemAdminUserId = Guid.Parse("ad000000-0000-4000-8000-000000000001");
    public static readonly Guid AliceUserId = Guid.Parse("a11ce000-0000-4000-8000-000000000001");
    public static readonly Guid BobUserId = Guid.Parse("b0b00000-0000-4000-8000-000000000002");

    public static async Task SeedAsync(
        EaToolDbContext db,
        IPasswordHasher<AppUser> passwordHasher,
        IConfiguration configuration,
        bool seedDemoUsers,
        bool allowInsecureAdminPassword = false,
        CancellationToken ct = default,
        ILogger? logger = null)
    {
        var adminEmail = configuration["Admin:Email"];
        var adminDisplayName = configuration["Admin:DisplayName"] ?? "System Admin";
        var adminPassword = configuration["Admin:Password"];

        if (!string.IsNullOrWhiteSpace(adminEmail) && !string.IsNullOrWhiteSpace(adminPassword))
        {
            if (!allowInsecureAdminPassword && StartupSecretsValidator.IsInsecureAdminPassword(adminPassword))
            {
                throw new InvalidOperationException(
                    "Admin:Password must be at least 8 characters long and must not use a default development password or a placeholder value outside Development/Testing.");
            }

            var admin = await EnsureUserAsync(
                db,
                passwordHasher,
                id: SystemAdminUserId,
                email: adminEmail,
                displayName: adminDisplayName,
                password: adminPassword,
                isSuperAdmin: true,
                ct: ct,
                logger: logger);

            if (!admin.IsSuperAdmin)
            {
                admin.IsSuperAdmin = true;
                await db.SaveChangesAsync(ct);
            }
        }

        if (!seedDemoUsers)
        {
            return;
        }

        if (!await db.Tenants.AnyAsync(t => t.Id == Tenant.InitialTenantId, ct))
        {
            db.Tenants.Add(new Tenant { Id = Tenant.InitialTenantId, Name = "Standard-Mandant" });
            await db.SaveChangesAsync(ct);
        }

        var demoTeam = await EnsureTeamAsync(
            db,
            id: DefaultDemoTeamId,
            name: "Energiehandel Architektur",
            description: "Standard-Demo-Team für kollaborative Enterprise-Architecture-Modelle",
            ct: ct);

        var alice = await EnsureUserAsync(
            db,
            passwordHasher,
            id: AliceUserId,
            email: "alice@example.com",
            displayName: "Alice Weber",
            password: "Demo1234!",
            isSuperAdmin: false,
            ct: ct,
            logger: logger);

        var bob = await EnsureUserAsync(
            db,
            passwordHasher,
            id: BobUserId,
            email: "bob@example.com",
            displayName: "Bob Klein",
            password: "Demo1234!",
            isSuperAdmin: false,
            ct: ct,
            logger: logger);

        await EnsureMembershipAsync(db, demoTeam.Id, alice.Id, TeamRoles.Editor, ct);
        await EnsureMembershipAsync(db, demoTeam.Id, bob.Id, TeamRoles.Editor, ct);
    }

    private static async Task<Team> EnsureTeamAsync(
        EaToolDbContext db,
        Guid id,
        string name,
        string description,
        CancellationToken ct)
    {
        var existing = await db.Teams.SingleOrDefaultAsync(t => t.Id == id || t.Name == name, ct);
        if (existing is not null)
        {
            return existing;
        }

        var team = new Team
        {
            TenantId = Tenant.InitialTenantId,
            Id = id,
            Name = name,
            Description = description,
            CreatedAt = DateTime.UtcNow
        };
        db.Teams.Add(team);
        await db.SaveChangesAsync(ct);
        return team;
    }

    private static async Task<AppUser> EnsureUserAsync(
        EaToolDbContext db,
        IPasswordHasher<AppUser> passwordHasher,
        Guid id,
        string email,
        string displayName,
        string password,
        bool isSuperAdmin,
        CancellationToken ct,
        ILogger? logger = null)
    {
        var normalizedEmail = email.Trim().ToLowerInvariant();
        // Also match by the fixed seed id: a restored database (e.g. a production dump) may hold this user under a
        // different e-mail. Inserting it again would violate PK_Users and keep the backend from starting.
        var existing = await db.Users.SingleOrDefaultAsync(u => u.Email == normalizedEmail || u.Id == id, ct);
        if (existing is not null)
        {
            if (!string.Equals(existing.Email, normalizedEmail, StringComparison.OrdinalIgnoreCase))
            {
                logger?.LogWarning(
                    "Seed user {SeedEmail} already exists as {ExistingEmail} (same id). Keeping the existing account; " +
                    "set Admin:Email / ADMIN_EMAIL to {ExistingEmail} to silence this warning.",
                    normalizedEmail, existing.Email, existing.Email);
            }
            return existing;
        }

        var user = new AppUser
        {
            Id = id,
            Email = normalizedEmail,
            DisplayName = displayName.Trim(),
            IsSuperAdmin = isSuperAdmin,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        user.PasswordHash = passwordHasher.HashPassword(user, password);

        db.Users.Add(user);
        await db.SaveChangesAsync(ct);
        return user;
    }

    private static async Task EnsureMembershipAsync(
        EaToolDbContext db,
        Guid teamId,
        Guid userId,
        string role,
        CancellationToken ct)
    {
        var exists = await db.TeamMembers.AnyAsync(m => m.TeamId == teamId && m.UserId == userId, ct);
        if (exists)
        {
            return;
        }

        var memberTenantId = await db.EnsureTenantMembershipAsync(teamId, userId, ct);
        db.TeamMembers.Add(new TeamMember
        {
            TenantId = memberTenantId,
            TeamId = teamId,
            UserId = userId,
            Role = role,
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync(ct);
    }
}
