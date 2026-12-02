using System.Security.Cryptography;
using EaTool.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services;

public static class ViewShortCodeGenerator
{
    // Unambiguous lowercase alphanumeric alphabet (omits 0, 1, i, l, o)
    private const string Alphabet = "23456789abcdefghjkmnpqrstuvwxyz";
    public const int CodeLength = 8;

    public static string GenerateCode()
    {
        Span<char> chars = stackalloc char[CodeLength];
        for (var i = 0; i < CodeLength; i++)
        {
            chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        }

        return new string(chars);
    }

    public static string Normalize(string code) => code.Trim().ToLowerInvariant();

    public static bool IsValidFormat(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return false;
        }

        var normalized = Normalize(code);
        if (normalized.Length is < 6 or > 32)
        {
            return false;
        }

        foreach (var ch in normalized)
        {
            if (!((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9')))
            {
                return false;
            }
        }

        return true;
    }

    public static async Task<string> GenerateUniqueAsync(
        EaToolDbContext db,
        ISet<string>? reservedCodes = null,
        CancellationToken ct = default)
    {
        const int maxAttempts = 20;
        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            var candidate = GenerateCode();
            if (reservedCodes is not null && reservedCodes.Contains(candidate))
            {
                continue;
            }

            var exists = await db.DiagramViews
                .AsNoTracking()
                .AnyAsync(v => v.ShortCode == candidate, ct);

            if (!exists)
            {
                reservedCodes?.Add(candidate);
                return candidate;
            }
        }

        throw new InvalidOperationException("Could not generate a unique short code for diagram view.");
    }
}
