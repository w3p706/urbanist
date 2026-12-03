using System.Text;

namespace EaTool.Api.Services;

/// <summary>
/// Centralizes startup validation for JWT signing secrets and initial admin credentials.
/// Strict validation is enforced for all environments other than Development and Testing
/// (e.g., Production, Staging, or custom deployment environments).
/// </summary>
public static class StartupSecretsValidator
{
    public const string DevJwtSecretFallback = "collaborative-ea-tool-super-secret-jwt-signing-key-2026-min-32-bytes!";
    public const string DockerDevJwtSecretFallback = "collaborative-ea-tool-docker-jwt-signing-secret-2026-min-32-chars!";
    public const string DefaultDevAdminPassword = "Admin1234!";
    public const string DefaultDemoUserPassword = "Demo1234!";
    public const int MinJwtSecretByteLength = 32;
    public const int MinAdminPasswordLength = 8;

    public static bool RequiresStrictSecrets(IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        return !environment.IsDevelopment() && !environment.IsEnvironment("Testing");
    }

    public static bool IsInsecureJwtSecret(string? jwtSecret)
    {
        if (string.IsNullOrWhiteSpace(jwtSecret))
        {
            return true;
        }

        if (Encoding.UTF8.GetByteCount(jwtSecret) < MinJwtSecretByteLength)
        {
            return true;
        }

        var trimmed = jwtSecret.Trim();
        return string.Equals(trimmed, DevJwtSecretFallback, StringComparison.Ordinal)
            || string.Equals(trimmed, DockerDevJwtSecretFallback, StringComparison.Ordinal)
            || jwtSecret.TrimStart().StartsWith("CHANGE_ME", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsInsecureAdminPassword(string? adminPassword)
    {
        if (string.IsNullOrWhiteSpace(adminPassword))
        {
            return false;
        }

        var trimmed = adminPassword.Trim();
        return trimmed.Length < MinAdminPasswordLength
            || string.Equals(trimmed, DefaultDevAdminPassword, StringComparison.Ordinal)
            || string.Equals(trimmed, DefaultDemoUserPassword, StringComparison.Ordinal)
            || trimmed.StartsWith("CHANGE_ME", StringComparison.OrdinalIgnoreCase);
    }

    public static void ValidateAdminPassword(string? configuredAdminPassword, IHostEnvironment environment)
    {
        if (RequiresStrictSecrets(environment) && IsInsecureAdminPassword(configuredAdminPassword))
        {
            throw new InvalidOperationException(
                $"In {environment.EnvironmentName}, Admin:Password (env: Admin__Password / ADMIN_PASSWORD) must be at least {MinAdminPasswordLength} characters long and must not use a default development password or a placeholder value.");
        }
    }

    public static string ValidateAndResolveJwtSecret(IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        var configuredSecret = configuration["Jwt:Secret"];
        if (RequiresStrictSecrets(environment))
        {
            if (IsInsecureJwtSecret(configuredSecret))
            {
                throw new InvalidOperationException(
                    $"In {environment.EnvironmentName}, Jwt:Secret (env: Jwt__Secret / JWT_SECRET) must be explicitly configured to a strong random value of at least {MinJwtSecretByteLength} bytes and must not use a development or placeholder default.");
            }

            ValidateAdminPassword(configuration["Admin:Password"], environment);
            return configuredSecret!;
        }

        return string.IsNullOrWhiteSpace(configuredSecret) ? DevJwtSecretFallback : configuredSecret;
    }
}
