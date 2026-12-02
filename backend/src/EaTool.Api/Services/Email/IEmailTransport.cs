namespace EaTool.Api.Services.Email;

public sealed record OutboundEmail(
    Guid MessageId,
    string ToEmail,
    string? ToName,
    string Subject,
    string HtmlBody,
    string TextBody);

public interface IEmailTransport
{
    Task SendAsync(OutboundEmail email, CancellationToken ct = default);
}

/// <summary>
/// Signals a non-retryable email delivery error (e.g. invalid credentials, forbidden, unverified sender domain)
/// so the outbox processor moves the message directly to DeadLetter without useless retries.
/// </summary>
public sealed class EmailDeliveryPermanentException : Exception
{
    public EmailDeliveryPermanentException(string message) : base(message) { }
    public EmailDeliveryPermanentException(string message, Exception innerException) : base(message, innerException) { }
}
