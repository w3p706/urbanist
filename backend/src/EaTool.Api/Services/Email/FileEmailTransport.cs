using System.Text.Json;
using Microsoft.Extensions.Options;

namespace EaTool.Api.Services.Email;

public sealed record WrittenEmailFileRecord(
    Guid MessageId,
    string FromEmail,
    string FromName,
    string ToEmail,
    string? ToName,
    string Subject,
    string TextBody,
    string HtmlBody,
    DateTime WrittenAtUtc);

/// <summary>
/// Local development and E2E/integration test email transport.
/// Atomically writes both a standards-compliant .eml file and a structured .json sidecar to disk.
/// </summary>
public sealed class FileEmailTransport : IEmailTransport
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private readonly IOptions<EmailOptions> _options;
    private readonly ILogger<FileEmailTransport> _logger;

    public FileEmailTransport(
        IOptions<EmailOptions> options,
        ILogger<FileEmailTransport> logger)
    {
        _options = options;
        _logger = logger;
    }

    public async Task SendAsync(OutboundEmail email, CancellationToken ct = default)
    {
        var cfg = _options.Value;
        var outputDir = string.IsNullOrWhiteSpace(cfg.FileOutputDirectory)
            ? Path.Combine(AppContext.BaseDirectory, "mail-drop")
            : cfg.FileOutputDirectory;

        Directory.CreateDirectory(outputDir);

        var timestamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff");
        var baseName = $"{timestamp}_{email.MessageId:N}";
        var emlPath = Path.Combine(outputDir, $"{baseName}.eml");
        var jsonPath = Path.Combine(outputDir, $"{baseName}.json");

        var mime = MailKitSmtpEmailTransport.BuildMimeMessage(cfg, email);
        var tmpEml = emlPath + ".tmp";
        await using (var fs = File.Create(tmpEml))
        {
            await mime.WriteToAsync(fs, ct);
        }
        File.Move(tmpEml, emlPath, overwrite: true);

        var record = new WrittenEmailFileRecord(
            email.MessageId,
            cfg.FromEmail,
            cfg.FromName,
            email.ToEmail,
            email.ToName,
            email.Subject,
            email.TextBody,
            email.HtmlBody,
            DateTime.UtcNow);

        var tmpJson = jsonPath + ".tmp";
        await File.WriteAllTextAsync(tmpJson, JsonSerializer.Serialize(record, JsonOptions), ct);
        File.Move(tmpJson, jsonPath, overwrite: true);

        _logger.LogInformation("Wrote email {MessageId} for {ToEmail} to {JsonPath}",
            email.MessageId, email.ToEmail, jsonPath);
    }
}
