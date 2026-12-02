using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using EaTool.Api.Domain;
using Microsoft.IdentityModel.Tokens;

namespace EaTool.Api.Services;

public sealed class JwtTokenService
{
    private const string RefreshTokenUse = "refresh";
    private const string TokenUseClaim = "token_use";
    private const string PasswordFingerprintClaim = "pwd_fp";

    private readonly IConfiguration _configuration;
    private readonly TimeProvider _timeProvider;

    public JwtTokenService(IConfiguration configuration, TimeProvider? timeProvider = null)
    {
        _configuration = configuration;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public string GenerateToken(AppUser user)
    {
        var secret = _configuration["Jwt:Secret"]
            ?? throw new InvalidOperationException("Jwt:Secret configuration is missing.");
        var issuer = _configuration["Jwt:Issuer"] ?? "EaTool.Api";
        var audience = _configuration["Jwt:Audience"] ?? "EaTool.Client";
        var expirationMinutes = int.TryParse(_configuration["Jwt:ExpirationMinutes"], out var mins) && mins > 0 ? mins : 720;

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString("D")),
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString("D")),
            new Claim(JwtRegisteredClaimNames.Email, user.Email),
            new Claim(ClaimTypes.Email, user.Email),
            new Claim(ClaimTypes.Name, user.DisplayName),
            new Claim("displayName", user.DisplayName),
            new Claim("isSuperAdmin", user.IsSuperAdmin ? "true" : "false"),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("D"))
        };

        var token = new JwtSecurityToken(
            issuer: issuer,
            audience: audience,
            claims: claims,
            notBefore: now,
            expires: now.AddMinutes(expirationMinutes),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public string GenerateRefreshToken(AppUser user)
    {
        var secret = _configuration["Jwt:Secret"]
            ?? throw new InvalidOperationException("Jwt:Secret configuration is missing.");
        var issuer = _configuration["Jwt:Issuer"] ?? "EaTool.Api";
        var audience = GetRefreshAudience();
        var refreshExpirationMinutes = int.TryParse(_configuration["Jwt:RefreshExpirationMinutes"], out var mins) && mins > 0
            ? mins
            : 20160; // 14 days sliding window

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString("D")),
            new Claim(TokenUseClaim, RefreshTokenUse),
            new Claim(PasswordFingerprintClaim, ComputePasswordFingerprint(user.PasswordHash)),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("D"))
        };

        var token = new JwtSecurityToken(
            issuer: issuer,
            audience: audience,
            claims: claims,
            notBefore: now,
            expires: now.AddMinutes(refreshExpirationMinutes),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public bool TryValidateRefreshToken(string? refreshToken, out Guid userId, out string passwordFingerprint)
    {
        userId = Guid.Empty;
        passwordFingerprint = string.Empty;

        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return false;
        }

        var secret = _configuration["Jwt:Secret"];
        if (string.IsNullOrWhiteSpace(secret))
        {
            return false;
        }

        var issuer = _configuration["Jwt:Issuer"] ?? "EaTool.Api";
        var audience = GetRefreshAudience();
        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };

        var parameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = issuer,
            ValidAudience = audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)),
            ClockSkew = TimeSpan.FromMinutes(1),
            LifetimeValidator = (notBefore, expires, _, validationParameters) =>
            {
                var now = _timeProvider.GetUtcNow().UtcDateTime;
                var skew = validationParameters.ClockSkew;
                if (notBefore.HasValue && now + skew < notBefore.Value)
                {
                    return false;
                }

                if (expires.HasValue && now - skew >= expires.Value)
                {
                    return false;
                }

                return true;
            }
        };

        try
        {
            var principal = handler.ValidateToken(refreshToken, parameters, out _);
            var tokenUse = principal.FindFirstValue(TokenUseClaim);
            if (!string.Equals(tokenUse, RefreshTokenUse, StringComparison.Ordinal))
            {
                return false;
            }

            var sub = principal.FindFirstValue(JwtRegisteredClaimNames.Sub)
                ?? principal.FindFirstValue(ClaimTypes.NameIdentifier);
            var fp = principal.FindFirstValue(PasswordFingerprintClaim);

            if (!Guid.TryParse(sub, out userId) || string.IsNullOrWhiteSpace(fp))
            {
                userId = Guid.Empty;
                return false;
            }

            passwordFingerprint = fp;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static string ComputePasswordFingerprint(string passwordHash)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(passwordHash ?? string.Empty));
        return Convert.ToHexString(bytes.AsSpan(0, 16));
    }

    private string GetRefreshAudience()
    {
        var audience = _configuration["Jwt:Audience"] ?? "EaTool.Client";
        return $"{audience}:refresh";
    }
}
