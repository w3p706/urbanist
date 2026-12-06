using System.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Data;

/// <summary>
/// Bootstraps the database schema and initial seed data on application startup.
/// Uses EF Core migrations (with a PostgreSQL advisory lock and automatic one-time legacy
/// baseline adoption) for PostgreSQL, and <c>EnsureCreatedAsync</c> for SQLite test runs.
/// </summary>
public static class DatabaseInitializer
{
    // Arbitrary fixed 64-bit advisory lock key scoped to Urbanist schema migrations.
    private const long MigrationAdvisoryLockKey = 648291735204192837L;

    public static async Task InitializeAsync(WebApplication app, CancellationToken ct = default)
    {
        const int maxAttempts = 10;
        var logger = app.Services.GetRequiredService<ILoggerFactory>()
            .CreateLogger("EaTool.Api.Data.DatabaseInitializer");

        StartupSecretsValidator.ValidateAdminPassword(app.Configuration["Admin:Password"], app.Environment);

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                using var scope = app.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();
                var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<AppUser>>();
                var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();

                if (db.Database.IsNpgsql())
                {
                    var autoMigrate = configuration.GetValue("Database:AutoMigrate", true);
                    if (autoMigrate)
                    {
                        await MigratePostgreSqlWithLockAsync(db, logger, ct);
                    }
                    else
                    {
                        logger.LogInformation("Automatic EF Core migrations are disabled (Database:AutoMigrate=false).");
                    }
                }
                else
                {
                    await db.Database.EnsureCreatedAsync(ct);
                }

                var seedDemoUsers = configuration.GetValue("SeedDemoUsers", app.Environment.IsDevelopment());
                var allowInsecureAdminPassword = !StartupSecretsValidator.RequiresStrictSecrets(app.Environment);
                await DbSeeder.SeedAsync(db, hasher, configuration, seedDemoUsers, allowInsecureAdminPassword, ct, logger);
                return;
            }
            catch (Exception ex) when (attempt < maxAttempts && !ct.IsCancellationRequested)
            {
                logger.LogWarning(
                    ex,
                    "Database initialization attempt {Attempt}/{MaxAttempts} failed. Retrying...",
                    attempt,
                    maxAttempts);
                await Task.Delay(TimeSpan.FromSeconds(1), ct);
            }
        }
    }

    private static async Task MigratePostgreSqlWithLockAsync(
        EaToolDbContext db,
        ILogger logger,
        CancellationToken ct)
    {
        var lockAcquired = false;
        var connection = db.Database.GetDbConnection();

        if (connection.State != ConnectionState.Open)
        {
            await db.Database.OpenConnectionAsync(ct);
        }

        try
        {
            await ExecuteAdvisoryLockCommandAsync(connection, "SELECT pg_advisory_lock(@lockKey);", ct);
            lockAcquired = true;

            await LegacySchemaBaselineAdopter.AdoptIfNeededAsync(db, logger, ct);
            await db.Database.MigrateAsync(ct);
        }
        finally
        {
            if (lockAcquired && connection.State == ConnectionState.Open)
            {
                try
                {
                    await ExecuteAdvisoryLockCommandAsync(connection, "SELECT pg_advisory_unlock(@lockKey);", CancellationToken.None);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Failed to explicitly release PostgreSQL migration advisory lock; it will release when the connection closes.");
                }
            }

            await db.Database.CloseConnectionAsync();
        }
    }

    private static async Task ExecuteAdvisoryLockCommandAsync(
        System.Data.Common.DbConnection connection,
        string sql,
        CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;

        var parameter = command.CreateParameter();
        parameter.ParameterName = "@lockKey";
        parameter.Value = MigrationAdvisoryLockKey;
        command.Parameters.Add(parameter);

        await command.ExecuteNonQueryAsync(ct);
    }
}
