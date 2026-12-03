using System.Net;
using System.Net.Http.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class StartupSecretsValidationTests
{
    private const string StrongJwtSecret = "staging-random-signing-secret-with-more-than-32-bytes-entropy-2026!";
    private const string StrongAdminPassword = "Staging-Strong-Admin-Password-2026!";

    [Theory]
    [InlineData("Development", false)]
    [InlineData("Testing", false)]
    [InlineData("Staging", true)]
    [InlineData("Production", true)]
    [InlineData("PreProd", true)]
    public void RequiresStrictSecrets_MatchesExpectedEnvironmentPolicy(string environmentName, bool expected)
    {
        var env = new StubHostEnvironment(environmentName);
        Assert.Equal(expected, StartupSecretsValidator.RequiresStrictSecrets(env));
    }

    [Theory]
    [InlineData("Staging", null)]
    [InlineData("Staging", "")]
    [InlineData("Staging", "   ")]
    [InlineData("Staging", "too-short-secret")]
    [InlineData("Staging", StartupSecretsValidator.DevJwtSecretFallback)]
    [InlineData("Staging", StartupSecretsValidator.DockerDevJwtSecretFallback)]
    [InlineData("Staging", "CHANGE_ME_MIN_32_CHARS_RANDOM_JWT_SIGNING_SECRET")]
    [InlineData("Production", null)]
    [InlineData("Production", StartupSecretsValidator.DevJwtSecretFallback)]
    [InlineData("Production", StartupSecretsValidator.DockerDevJwtSecretFallback)]
    [InlineData("Production", "CHANGE_ME_MIN_32_CHARS_RANDOM_JWT_SIGNING_SECRET")]
    [InlineData("PreProd", StartupSecretsValidator.DevJwtSecretFallback)]
    public void ValidateAndResolveJwtSecret_RejectsInsecureJwtSecretsInStrictEnvironments(
        string environmentName,
        string? jwtSecret)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Secret"] = jwtSecret
            })
            .Build();

        var env = new StubHostEnvironment(environmentName);

        Assert.Throws<InvalidOperationException>(() =>
            StartupSecretsValidator.ValidateAndResolveJwtSecret(config, env));
    }

    [Theory]
    [InlineData("Staging", StartupSecretsValidator.DefaultDevAdminPassword)]
    [InlineData("Staging", StartupSecretsValidator.DefaultDemoUserPassword)]
    [InlineData("Staging", "CHANGE_ME_STRONG_ADMIN_PASSWORD")]
    [InlineData("Staging", "short7!")]
    [InlineData("Production", StartupSecretsValidator.DefaultDevAdminPassword)]
    [InlineData("Production", StartupSecretsValidator.DefaultDemoUserPassword)]
    [InlineData("Production", "CHANGE_ME_STRONG_ADMIN_PASSWORD")]
    [InlineData("Production", "short7!")]
    public void ValidateAndResolveJwtSecret_RejectsInsecureAdminPasswordsInStrictEnvironments(
        string environmentName,
        string adminPassword)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Secret"] = StrongJwtSecret,
                ["Admin:Password"] = adminPassword
            })
            .Build();

        var env = new StubHostEnvironment(environmentName);

        Assert.Throws<InvalidOperationException>(() =>
            StartupSecretsValidator.ValidateAndResolveJwtSecret(config, env));
    }

    [Theory]
    [InlineData("Staging", StrongAdminPassword)]
    [InlineData("Staging", null)]
    [InlineData("Staging", "")]
    [InlineData("Production", StrongAdminPassword)]
    [InlineData("Production", null)]
    [InlineData("Production", "")]
    public void ValidateAndResolveJwtSecret_AllowsStrongSecretAndStrongOrOmittedAdminPassword(
        string environmentName,
        string? adminPassword)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Secret"] = StrongJwtSecret,
                ["Admin:Password"] = adminPassword
            })
            .Build();

        var env = new StubHostEnvironment(environmentName);

        var resolved = StartupSecretsValidator.ValidateAndResolveJwtSecret(config, env);
        Assert.Equal(StrongJwtSecret, resolved);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    public void ValidateAndResolveJwtSecret_ResolvesFallbackInDevelopmentAndTesting(string environmentName)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Secret"] = "",
                ["Admin:Password"] = StartupSecretsValidator.DefaultDevAdminPassword
            })
            .Build();

        var env = new StubHostEnvironment(environmentName);

        var resolved = StartupSecretsValidator.ValidateAndResolveJwtSecret(config, env);
        Assert.Equal(StartupSecretsValidator.DevJwtSecretFallback, resolved);
    }

    [Fact]
    public void StagingHost_WithDefaultRepoConfig_RefusesToStart()
    {
        using var factory = new EnvironmentConfiguredWebApplicationFactory("Staging");
        var ex = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        Assert.Contains("Jwt:Secret", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void StagingHost_WithDockerDevJwtSecretFallback_RefusesToStart()
    {
        using var factory = new EnvironmentConfiguredWebApplicationFactory(
            "Staging",
            new Dictionary<string, string?>
            {
                ["Jwt:Secret"] = StartupSecretsValidator.DockerDevJwtSecretFallback,
                ["Admin:Email"] = "staging-admin@example.com",
                ["Admin:Password"] = StrongAdminPassword
            });

        var ex = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        Assert.Contains("Jwt:Secret", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void StagingHost_WithStrongJwtSecretAndDefaultAdminPassword_RefusesToStart()
    {
        using var factory = new EnvironmentConfiguredWebApplicationFactory(
            "Staging",
            new Dictionary<string, string?>
            {
                ["Jwt:Secret"] = StrongJwtSecret,
                ["Admin:Email"] = "staging-admin@example.com",
                ["Admin:Password"] = StartupSecretsValidator.DefaultDevAdminPassword
            });

        var ex = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        Assert.Contains("Admin:Password", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StagingHost_WithExplicitStrongSecrets_StartsWithoutDemoUsersAndRejectsDefaultAdminPassword()
    {
        using var factory = new EnvironmentConfiguredWebApplicationFactory(
            "Staging",
            new Dictionary<string, string?>
            {
                ["Jwt:Secret"] = StrongJwtSecret,
                ["Admin:Email"] = "staging-admin@example.com",
                ["Admin:Password"] = StrongAdminPassword
            });

        using var client = factory.CreateClient();

        var healthResponse = await client.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, healthResponse.StatusCode);

        var strongLoginResponse = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("staging-admin@example.com", StrongAdminPassword));
        Assert.Equal(HttpStatusCode.OK, strongLoginResponse.StatusCode);

        var defaultAdminLogin = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("admin@example.com", StartupSecretsValidator.DefaultDevAdminPassword));
        Assert.Equal(HttpStatusCode.Unauthorized, defaultAdminLogin.StatusCode);

        var aliceDemoLogin = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("alice@example.com", StartupSecretsValidator.DefaultDemoUserPassword));
        Assert.Equal(HttpStatusCode.Unauthorized, aliceDemoLogin.StatusCode);

        var bobDemoLogin = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("bob@example.com", StartupSecretsValidator.DefaultDemoUserPassword));
        Assert.Equal(HttpStatusCode.Unauthorized, bobDemoLogin.StatusCode);
    }

    [Fact]
    public async Task DbSeeder_WhenInsecureAdminPasswordDisallowed_ThrowsAndCreatesNoUsers()
    {
        var tempDbPath = Path.Combine(Path.GetTempPath(), $"eatool_seeder_test_{Guid.NewGuid():N}.db");
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = tempDbPath,
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString();

        try
        {
            var options = new DbContextOptionsBuilder<EaToolDbContext>()
                .UseSqlite(connectionString)
                .Options;

            await using var db = new EaToolDbContext(options);
            await db.Database.EnsureCreatedAsync();

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Admin:Email"] = "admin@example.com",
                    ["Admin:DisplayName"] = "System Admin",
                    ["Admin:Password"] = StartupSecretsValidator.DefaultDevAdminPassword
                })
                .Build();

            var hasher = new PasswordHasher<AppUser>();

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                DbSeeder.SeedAsync(
                    db,
                    hasher,
                    config,
                    seedDemoUsers: false,
                    allowInsecureAdminPassword: false));

            Assert.Equal(0, await db.Users.CountAsync());
        }
        finally
        {
            using var conn = new SqliteConnection(connectionString);
            SqliteConnection.ClearPool(conn);
            TryDeleteFile(tempDbPath);
            TryDeleteFile(tempDbPath + "-wal");
            TryDeleteFile(tempDbPath + "-shm");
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

    private sealed class StubHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "EaTool.Api";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class EnvironmentConfiguredWebApplicationFactory : WebApplicationFactory<Program>
    {
        private readonly string _environmentName;
        private readonly IReadOnlyDictionary<string, string?> _overrides;
        private readonly string _dbFilePath;
        private readonly string _connectionString;
        private readonly string _mailDropDirectory;

        public EnvironmentConfiguredWebApplicationFactory(
            string environmentName,
            IReadOnlyDictionary<string, string?>? overrides = null)
        {
            _environmentName = environmentName;
            _overrides = overrides ?? new Dictionary<string, string?>();

            var tempRoot = Path.GetTempPath();
            var runId = Guid.NewGuid().ToString("N");
            _dbFilePath = Path.Combine(tempRoot, $"eatool_env_test_{runId}.db");
            _mailDropDirectory = Path.Combine(tempRoot, $"eatool_env_mail_{runId}");
            Directory.CreateDirectory(_mailDropDirectory);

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
            builder.UseEnvironment(_environmentName);
            builder.UseSetting("App:PublicBaseUrl", "http://localhost:8080");
            builder.UseSetting("Email:Transport", "File");
            builder.UseSetting("Email:FileOutputDirectory", _mailDropDirectory);

            foreach (var (key, value) in _overrides)
            {
                builder.UseSetting(key, value);
            }

            builder.ConfigureAppConfiguration((_, configBuilder) =>
            {
                var settings = new Dictionary<string, string?>
                {
                    ["App:PublicBaseUrl"] = "http://localhost:8080",
                    ["Email:Transport"] = "File",
                    ["Email:FileOutputDirectory"] = _mailDropDirectory
                };

                foreach (var (key, value) in _overrides)
                {
                    settings[key] = value;
                }

                configBuilder.AddInMemoryCollection(settings);
            });

            builder.ConfigureServices(services =>
            {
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
                });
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

                try
                {
                    if (Directory.Exists(_mailDropDirectory))
                    {
                        Directory.Delete(_mailDropDirectory, recursive: true);
                    }
                }
                catch
                {
                    // Best-effort cleanup of temp mail directory
                }
            }
        }
    }
}
