using System.Data.Common;
using System.Net;
using EaTool.Api.Data;
using EaTool.Api.Services;
using EaTool.Api.Services.Ai;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EaTool.Api.Tests;

public sealed class TestWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly string _dbFilePath;
    private readonly string _connectionString;
    private readonly IChatClient? _chatClientOverride;
    private readonly TimeProvider? _timeProviderOverride;
    private readonly IAiModelCatalogService? _catalogServiceOverride;
    private readonly IReadOnlyDictionary<string, string?>? _configurationOverrides;

    public string MailDropDirectory { get; }

    public TestWebApplicationFactory(
        IChatClient? chatClientOverride = null,
        TimeProvider? timeProviderOverride = null,
        IAiModelCatalogService? catalogServiceOverride = null,
        IReadOnlyDictionary<string, string?>? configurationOverrides = null)
    {
        _chatClientOverride = chatClientOverride;
        _timeProviderOverride = timeProviderOverride;
        _catalogServiceOverride = catalogServiceOverride;
        _configurationOverrides = configurationOverrides;
        var tempRoot = Path.GetTempPath();
        var runId = Guid.NewGuid().ToString("N");
        _dbFilePath = Path.Combine(tempRoot, $"eatool_test_{runId}.db");
        MailDropDirectory = Path.Combine(tempRoot, $"eatool_mail_{runId}");
        Directory.CreateDirectory(MailDropDirectory);

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _dbFilePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Default,
            DefaultTimeout = 10
        }.ToString();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureAppConfiguration((_, configBuilder) =>
        {
            configBuilder.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Secret"] = StartupSecretsValidator.DevJwtSecretFallback,
                ["Admin:Email"] = "admin@example.com",
                ["Admin:DisplayName"] = "System Admin",
                ["Admin:Password"] = StartupSecretsValidator.DefaultDevAdminPassword,
                ["App:PublicBaseUrl"] = "http://localhost:8080",
                ["Email:Transport"] = "File",
                ["Email:FileOutputDirectory"] = MailDropDirectory,
                ["Email:Outbox:PollIntervalSeconds"] = "1",
                ["Email:Outbox:BaseDelaySeconds"] = "1",
                ["Email:Outbox:MaxAttempts"] = "4",
                ["SeedDemoUsers"] = "true"
            });

            if (_configurationOverrides is not null)
            {
                configBuilder.AddInMemoryCollection(_configurationOverrides);
            }
        });

        builder.ConfigureServices(services =>
        {
            services.AddTransient<IStartupFilter, TestServerRemoteIpStartupFilter>();
            // Remove the production Npgsql DbContext registration
            services.RemoveAll<DbContextOptions<EaToolDbContext>>();
            services.RemoveAll<EaToolDbContext>();

            var configDescriptors = services
                .Where(d => d.ServiceType.IsGenericType &&
                            d.ServiceType.GetGenericTypeDefinition().Name.StartsWith("IDbContextOptionsConfiguration", StringComparison.Ordinal))
                .ToList();
            foreach (var descriptor in configDescriptors)
            {
                services.Remove(descriptor);
            }

            services.AddDbContext<EaToolDbContext>(options =>
            {
                options.UseSqlite(_connectionString);
                options.AddInterceptors(new SqlitePragmaInterceptor());
            });

            if (_chatClientOverride is not null)
            {
                services.RemoveAll<IChatClient>();
                services.AddSingleton(_chatClientOverride);
            }

            if (_timeProviderOverride is not null)
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton(_timeProviderOverride);
            }

            if (_catalogServiceOverride is not null)
            {
                services.RemoveAll<IAiModelCatalogService>();
                services.AddSingleton(_catalogServiceOverride);
            }
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing)
        {
            using var connection = new SqliteConnection(_connectionString);
            SqliteConnection.ClearPool(connection);
            TryDeleteFile(_dbFilePath);
            TryDeleteFile(_dbFilePath + "-wal");
            TryDeleteFile(_dbFilePath + "-shm");
            TryDeleteDirectory(MailDropDirectory);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup of temp SQLite files
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // Best-effort cleanup of temp mail directory
        }
    }

    private sealed class SqlitePragmaInterceptor : DbConnectionInterceptor
    {
        public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
        {
            ApplyPragmas(connection);
            base.ConnectionOpened(connection, eventData);
        }

        public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            await ApplyPragmasAsync(connection, cancellationToken);
            await base.ConnectionOpenedAsync(connection, eventData, cancellationToken);
        }

        private static void ApplyPragmas(DbConnection connection)
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "PRAGMA foreign_keys = ON; PRAGMA journal_mode = WAL; PRAGMA busy_timeout = 5000;";
            cmd.ExecuteNonQuery();
        }

        private static async Task ApplyPragmasAsync(DbConnection connection, CancellationToken ct)
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "PRAGMA foreign_keys = ON; PRAGMA journal_mode = WAL; PRAGMA busy_timeout = 5000;";
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    private sealed class TestServerRemoteIpStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        {
            return app =>
            {
                app.Use(async (context, nextMiddleware) =>
                {
                    context.Connection.RemoteIpAddress ??= IPAddress.Loopback;
                    await nextMiddleware();
                });

                next(app);
            };
        }
    }
}
