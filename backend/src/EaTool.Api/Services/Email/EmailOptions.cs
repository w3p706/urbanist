namespace EaTool.Api.Services.Email;

public sealed class EmailOptions
{
    public const string SectionName = "Email";

    /// <summary>
    /// "File" (local dev & E2E/integration tests), "Scaleway" (Scaleway TEM REST API), or "Smtp" (MailKit).
    /// </summary>
    public string Transport { get; set; } = "File";

    public string FromEmail { get; set; } = "noreply@urbanist.local";
    public string FromName { get; set; } = "Urbanist";
    public string FileOutputDirectory { get; set; } = "mail-drop";

    public EmailOutboxOptions Outbox { get; set; } = new();
    public SmtpEmailOptions Smtp { get; set; } = new();
    public ScalewayEmailOptions Scaleway { get; set; } = new();
}

public sealed class ScalewayEmailOptions
{
    public string Region { get; set; } = "fr-par";
    public string ProjectId { get; set; } = string.Empty;
    public string SecretKey { get; set; } = string.Empty;
    public string BaseUrl { get; set; } = "https://api.scaleway.com";
    public int TimeoutSeconds { get; set; } = 30;
}

public sealed class EmailOutboxOptions
{
    public int PollIntervalSeconds { get; set; } = 5;
    public int BatchSize { get; set; } = 10;
    public int LeaseSeconds { get; set; } = 120;
    public int MaxAttempts { get; set; } = 6;
    public int BaseDelaySeconds { get; set; } = 15;
    public int MaxDelaySeconds { get; set; } = 3600;

    /// <summary>
    /// Delay before comment mention/reply notifications are bundled into a digest email (default: 300s = 5 minutes).
    /// </summary>
    public int CommentDigestDelaySeconds { get; set; } = 300;
}

public sealed class SmtpEmailOptions
{
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;

    /// <summary>
    /// StartTls | SslOnConnect | Auto | None
    /// </summary>
    public string Security { get; set; } = "StartTls";

    public int TimeoutSeconds { get; set; } = 30;
}
