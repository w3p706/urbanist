using EaTool.Api.Data;
using EaTool.Api.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace EaTool.Api.Tests;

/// <summary>A restored database (e.g. a production dump) may hold the seed users under different e-mails.</summary>
public sealed class DbSeederRestoredDatabaseTests : IDisposable
{
    private readonly TestWebApplicationFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Seed_DoesNotFail_WhenSeedUserIdExistsUnderDifferentEmail()
    {
        _ = _factory.CreateClient(); // starts the host and seeds
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<AppUser>>();

        var admin = await db.Users.SingleAsync(u => u.Id == DbSeeder.SystemAdminUserId);
        admin.Email = "kontakt@example.org";
        await db.SaveChangesAsync();

        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Admin:Email"] = "admin@example.com",
            ["Admin:Password"] = "Admin1234!"
        }).Build();

        await DbSeeder.SeedAsync(db, hasher, config, seedDemoUsers: true, allowInsecureAdminPassword: true);

        Assert.Equal("kontakt@example.org", (await db.Users.SingleAsync(u => u.Id == DbSeeder.SystemAdminUserId)).Email);
        Assert.Equal(1, await db.Users.CountAsync(u => u.Id == DbSeeder.SystemAdminUserId));
    }
}
