using EaTool.Api.Data;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class MigrationsConsistencyTests
{
    private static EaToolDbContext CreateOfflinePostgreSqlContext()
    {
        var options = new DbContextOptionsBuilder<EaToolDbContext>()
            .UseNpgsql("Host=localhost;Port=5432;Database=eatool_migration_check;Username=eatool;Password=unused")
            .Options;

        return new EaToolDbContext(options);
    }

    [Fact]
    public void EaToolDbContext_HasNoPendingModelChanges_ForPostgreSql()
    {
        using var db = CreateOfflinePostgreSqlContext();

        var migrations = db.Database.GetMigrations().ToList();
        Assert.NotEmpty(migrations);

        Assert.False(
            db.Database.HasPendingModelChanges(),
            "EaToolDbContext has model changes that are not captured in an EF Core migration. " +
            "Run 'dotnet tool restore && dotnet ef migrations add <MigrationName> --project backend/src/EaTool.Api' to add one.");
    }

    [Fact]
    public void LegacySchemaBaselineAdopter_MatchesFirstMigrationId()
    {
        using var db = CreateOfflinePostgreSqlContext();

        var firstMigrationId = db.Database.GetMigrations().FirstOrDefault();
        Assert.Equal(LegacySchemaBaselineAdopter.InitialBaselineMigrationId, firstMigrationId);
    }

    [Fact]
    public void DesignTimeDbContextFactory_CreatesNpgsqlContextOffline()
    {
        var factory = new EaToolDbContextFactory();
        using var db = factory.CreateDbContext([]);

        Assert.True(db.Database.IsNpgsql());
        Assert.False(db.Database.HasPendingModelChanges());
    }
}
