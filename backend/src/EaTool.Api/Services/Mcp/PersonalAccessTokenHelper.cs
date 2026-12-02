using EaTool.Api.Domain;

namespace EaTool.Api.Services.Mcp;

public static class PersonalAccessTokenHelper
{
    public const string TokenPrefix = "urb_pat_";

    public static string GenerateRawToken() =>
        TokenPrefix + InvitationTokenHelper.GenerateRawToken();

    public static bool LooksLikePersonalAccessToken(string? rawToken) =>
        !string.IsNullOrWhiteSpace(rawToken) &&
        rawToken.Trim().StartsWith(TokenPrefix, StringComparison.Ordinal);

    public static string ComputeHash(string rawToken) =>
        InvitationTokenHelper.ComputeHash(rawToken);

    public static string BuildHint(string rawToken)
    {
        var trimmed = rawToken.Trim();
        if (trimmed.Length <= 18)
        {
            return trimmed;
        }

        return $"{trimmed[..12]}…{trimmed[^4..]}";
    }

    public static string GetStatus(PersonalAccessToken token, DateTime utcNow)
    {
        if (token.RevokedAt.HasValue)
        {
            return "Revoked";
        }

        if (token.ExpiresAt.HasValue && token.ExpiresAt.Value <= utcNow)
        {
            return "Expired";
        }

        return "Active";
    }
}
