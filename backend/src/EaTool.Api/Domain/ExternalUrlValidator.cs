namespace EaTool.Api.Domain;

/// <summary>
/// Central normalization and validation for optional external links (<c>ModelElement.ExternalUrl</c>).
/// Only <c>http://</c> and <c>https://</c> URLs with a non-empty host and at most 2048 characters are accepted.
/// </summary>
public static class ExternalUrlValidator
{
    public const int MaxLength = 2048;

    public static bool TryNormalize(string? raw, out string? normalized, out string? error)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            normalized = null;
            error = null;
            return true;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length > MaxLength)
        {
            normalized = null;
            error = $"Link darf maximal {MaxLength} Zeichen lang sein.";
            return false;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
            (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
             !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) ||
            string.IsNullOrWhiteSpace(uri.Host))
        {
            normalized = null;
            error = "Link muss eine gültige http://- oder https://-URL sein.";
            return false;
        }

        normalized = trimmed;
        error = null;
        return true;
    }
}
