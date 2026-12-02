using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace EaTool.Api.Services.Email;

public sealed class MailKitSmtpEmailTransport : IEmailTransport
{
    private readonly IOptions<EmailOptions> _options;
    private readonly ILogger<MailKitSmtpEmailTransport> _logger;

    public MailKitSmtpEmailTransport(
        IOptions<EmailOptions> options,
        ILogger<MailKitSmtpEmailTransport> logger)
    {
        _options = options;
        _logger = logger;
    }

    public async Task SendAsync(OutboundEmail email, CancellationToken ct = default)
    {
        var cfg = _options.Value;
        var smtp = cfg.Smtp;
        if (string.IsNullOrWhiteSpace(smtp.Host))
        {
            throw new InvalidOperationException("Email:Smtp:Host is not configured.");
        }

        var message = BuildMimeMessage(cfg, email);

        using var client = new SmtpClient
        {
            Timeout = Math.Max(5, smtp.TimeoutSeconds) * 1000
        };

        var security = ParseSecurityOptions(smtp.Security);
        await client.ConnectAsync(smtp.Host, smtp.Port, security, ct);

        if (!string.IsNullOrWhiteSpace(smtp.Username))
        {
            await client.AuthenticateAsync(smtp.Username, smtp.Password ?? string.Empty, ct);
        }

        await client.SendAsync(message, ct);
        await client.DisconnectAsync(quit: true, ct);

        _logger.LogInformation("Sent email {MessageId} to {ToEmail} via SMTP {Host}:{Port}",
            email.MessageId, email.ToEmail, smtp.Host, smtp.Port);
    }

    internal static MimeMessage BuildMimeMessage(EmailOptions cfg, OutboundEmail email)
    {
        var message = new MimeMessage();
        message.MessageId = $"{email.MessageId:D}@urbanist";
        message.From.Add(new MailboxAddress(cfg.FromName, cfg.FromEmail));
        message.To.Add(new MailboxAddress(email.ToName ?? string.Empty, email.ToEmail));
        message.Subject = email.Subject;

        var builder = new BodyBuilder
        {
            TextBody = email.TextBody,
            HtmlBody = email.HtmlBody
        };
        message.Body = builder.ToMessageBody();
        return message;
    }

    private static SecureSocketOptions ParseSecurityOptions(string? security) =>
        security?.Trim().ToLowerInvariant() switch
        {
            "none" => SecureSocketOptions.None,
            "sslonconnect" or "ssl" or "tls" => SecureSocketOptions.SslOnConnect,
            "auto" => SecureSocketOptions.Auto,
            _ => SecureSocketOptions.StartTls
        };
}
