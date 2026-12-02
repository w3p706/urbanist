using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace EaTool.Api.Services.Email;

/// <summary>
/// Sends transactional emails via Scaleway Transactional Email (TEM) REST API over HTTPS (port 443).
/// </summary>
public sealed class ScalewayApiEmailTransport : IEmailTransport
{
    public const string HttpClientName = "ScalewayTem";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IOptions<EmailOptions> _options;
    private readonly ILogger<ScalewayApiEmailTransport> _logger;

    public ScalewayApiEmailTransport(
        IHttpClientFactory httpClientFactory,
        IOptions<EmailOptions> options,
        ILogger<ScalewayApiEmailTransport> logger)
    {
        _httpClientFactory = httpClientFactory;
        _options = options;
        _logger = logger;
    }

    public async Task SendAsync(OutboundEmail email, CancellationToken ct = default)
    {
        var cfg = _options.Value;
        var scw = cfg.Scaleway;

        if (string.IsNullOrWhiteSpace(scw.SecretKey))
        {
            throw new EmailDeliveryPermanentException("Scaleway TEM SecretKey (SCW_SECRET_KEY) is not configured.");
        }

        if (string.IsNullOrWhiteSpace(scw.ProjectId))
        {
            throw new EmailDeliveryPermanentException("Scaleway TEM ProjectId (SCW_DEFAULT_PROJECT_ID) is not configured.");
        }

        var region = string.IsNullOrWhiteSpace(scw.Region) ? "fr-par" : scw.Region.Trim();
        var baseUrl = (string.IsNullOrWhiteSpace(scw.BaseUrl) ? "https://api.scaleway.com" : scw.BaseUrl).TrimEnd('/');
        var endpoint = $"{baseUrl}/transactional-email/v1alpha1/regions/{Uri.EscapeDataString(region)}/emails";

        var payload = new ScalewaySendEmailRequest(
            From: new ScalewayEmailAddress(cfg.FromEmail, string.IsNullOrWhiteSpace(cfg.FromName) ? null : cfg.FromName),
            To: [new ScalewayEmailAddress(email.ToEmail, string.IsNullOrWhiteSpace(email.ToName) ? null : email.ToName)],
            Subject: email.Subject,
            Text: email.TextBody,
            Html: email.HtmlBody,
            ProjectId: scw.ProjectId.Trim());

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(payload, options: JsonOptions)
        };
        request.Headers.Add("X-Auth-Token", scw.SecretKey.Trim());

        var client = _httpClientFactory.CreateClient(HttpClientName);
        using var response = await client.SendAsync(request, ct);
        var responseBody = await response.Content.ReadAsStringAsync(ct);

        if (response.IsSuccessStatusCode)
        {
            var remoteId = TryExtractRemoteEmailId(responseBody);
            _logger.LogInformation(
                "Sent email {MessageId} to {ToEmail} via Scaleway TEM ({Region}), remoteId={RemoteId}",
                email.MessageId, email.ToEmail, region, remoteId ?? "unknown");
            return;
        }

        var snippet = responseBody.Length > 500 ? responseBody[..500] : responseBody;
        var errorMessage = $"Scaleway TEM API error {(int)response.StatusCode} ({response.ReasonPhrase}): {snippet}";

        // 4xx (except 408 RequestTimeout and 429 TooManyRequests) are permanent config/validation errors
        var statusCode = response.StatusCode;
        var isPermanentClientError =
            (int)statusCode >= 400 &&
            (int)statusCode < 500 &&
            statusCode != HttpStatusCode.RequestTimeout &&
            statusCode != HttpStatusCode.TooManyRequests;

        if (isPermanentClientError)
        {
            throw new EmailDeliveryPermanentException(errorMessage);
        }

        throw new HttpRequestException(errorMessage, null, statusCode);
    }

    private static string? TryExtractRemoteEmailId(string responseBody)
    {
        if (string.IsNullOrWhiteSpace(responseBody)) return null;
        try
        {
            using var doc = JsonDocument.Parse(responseBody);
            if (doc.RootElement.TryGetProperty("emails", out var emails) &&
                emails.ValueKind == JsonValueKind.Array &&
                emails.GetArrayLength() > 0 &&
                emails[0].TryGetProperty("id", out var idProp))
            {
                return idProp.GetString();
            }
        }
        catch (JsonException)
        {
            // Ignore non-JSON or unexpected response shape
        }

        return null;
    }

    private sealed record ScalewayEmailAddress(string Email, string? Name);

    private sealed record ScalewaySendEmailRequest(
        ScalewayEmailAddress From,
        IReadOnlyList<ScalewayEmailAddress> To,
        string Subject,
        string Text,
        string Html,
        string ProjectId);
}
