using System.Net;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using Microsoft.Extensions.Options;

namespace EaTool.Api.Services.Email;

public sealed class EmailOutboxService
{
    private readonly IOptions<EmailOptions> _emailOptions;
    private readonly IConfiguration _configuration;
    private readonly EmailOutboxSignal _signal;
    private readonly TimeProvider _timeProvider;

    public EmailOutboxService(
        IOptions<EmailOptions> emailOptions,
        IConfiguration configuration,
        EmailOutboxSignal signal,
        TimeProvider? timeProvider = null)
    {
        _emailOptions = emailOptions;
        _configuration = configuration;
        _signal = signal;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Adds an email message to the current DbContext so it commits atomically with business data.
    /// Call <see cref="NotifyWorker"/> after committing the transaction.
    /// </summary>
    public EmailOutboxMessage Enqueue(
        EaToolDbContext db,
        string toEmail,
        string? toName,
        string subject,
        string htmlBody,
        string textBody)
    {
        var maxAttempts = Math.Max(1, _emailOptions.Value.Outbox.MaxAttempts);
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var msg = new EmailOutboxMessage
        {
            Id = Guid.NewGuid(),
            ToEmail = toEmail.Trim().ToLowerInvariant(),
            ToName = toName?.Trim() ?? string.Empty,
            Subject = subject.Trim(),
            HtmlBody = htmlBody,
            TextBody = textBody,
            Status = EmailOutboxStatuses.Pending,
            AttemptCount = 0,
            MaxAttempts = maxAttempts,
            NextAttemptAt = now,
            CreatedAt = now
        };

        db.EmailOutboxMessages.Add(msg);
        return msg;
    }

    public EmailOutboxMessage EnqueueTeamInvitation(
        EaToolDbContext db,
        string toEmail,
        string teamName,
        string role,
        string invitedByDisplayName,
        string rawToken,
        DateTime expiresAtUtc)
    {
        var baseUrl = (_configuration["App:PublicBaseUrl"] ?? "http://localhost:8080").TrimEnd('/');
        var inviteUrl = $"{baseUrl}/accept-invite?token={Uri.EscapeDataString(rawToken)}";

        var safeTeam = WebUtility.HtmlEncode(teamName);
        var safeInviter = WebUtility.HtmlEncode(invitedByDisplayName);
        var safeRole = WebUtility.HtmlEncode(role);
        var safeUrl = WebUtility.HtmlEncode(inviteUrl);
        var expiresText = expiresAtUtc.ToString("yyyy-MM-dd HH:mm 'UTC'");

        var subject = $"Einladung zu Urbanist – Team „{teamName}“";

        var textBody = $"""
            Hallo,

            {invitedByDisplayName} hat dich zum Team „{teamName}“ in Urbanist eingeladen (Rolle: {role}).

            Öffne den folgenden Link, um die Einladung anzunehmen:
            {inviteUrl}

            Der Einladungslink ist gültig bis {expiresText}.

            Falls du diese Einladung nicht erwartet hast, kannst du diese E-Mail ignorieren.
            """;

        var htmlBody = $"""
            <!doctype html>
            <html lang="de">
            <body style="font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif; color: #1e293b; line-height: 1.5; max-width: 560px; margin: 0 auto; padding: 24px;">
              <h2 style="margin: 0 0 12px; color: #0f172a;">Einladung zu Urbanist</h2>
              <p><strong>{safeInviter}</strong> hat dich zum Team <strong>{safeTeam}</strong> eingeladen (Rolle: <strong>{safeRole}</strong>).</p>
              <p style="margin: 24px 0;">
                <a href="{safeUrl}" style="display: inline-block; padding: 10px 18px; background: #2563eb; color: #ffffff; text-decoration: none; border-radius: 8px; font-weight: 600;">
                  Einladung annehmen
                </a>
              </p>
              <p style="font-size: 13px; color: #475569;">Alternativ kannst du diesen Link direkt im Browser öffnen:<br/>
                <a href="{safeUrl}">{safeUrl}</a>
              </p>
              <p style="font-size: 12px; color: #64748b; margin-top: 24px;">
                Gültig bis {WebUtility.HtmlEncode(expiresText)}. Falls du diese Einladung nicht erwartet hast, ignoriere diese Nachricht.
              </p>
            </body>
            </html>
            """;

        return Enqueue(db, toEmail, null, subject, htmlBody, textBody);
    }

    public EmailOutboxMessage EnqueuePasswordReset(
        EaToolDbContext db,
        string toEmail,
        string displayName,
        string rawToken,
        DateTime expiresAtUtc)
    {
        var baseUrl = (_configuration["App:PublicBaseUrl"] ?? "http://localhost:8080").TrimEnd('/');
        var resetUrl = $"{baseUrl}/reset-password?token={Uri.EscapeDataString(rawToken)}";

        var safeName = WebUtility.HtmlEncode(displayName);
        var safeUrl = WebUtility.HtmlEncode(resetUrl);
        var expiresText = expiresAtUtc.ToString("yyyy-MM-dd HH:mm 'UTC'");

        var subject = "Urbanist – Passwort zurücksetzen";

        var textBody = $"""
            Hallo {displayName},

            für dein Urbanist-Konto wurde ein Zurücksetzen des Passworts angefordert.

            Öffne den folgenden Link, um ein neues Passwort festzulegen:
            {resetUrl}

            Der Link ist gültig bis {expiresText}.

            Falls du diese Anfrage nicht gestellt hast, kannst du diese E-Mail ignorieren – dein bisheriges Passwort bleibt unverändert.
            """;

        var htmlBody = $"""
            <!doctype html>
            <html lang="de">
            <body style="font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif; color: #1e293b; line-height: 1.5; max-width: 560px; margin: 0 auto; padding: 24px;">
              <h2 style="margin: 0 0 12px; color: #0f172a;">Passwort zurücksetzen</h2>
              <p>Hallo <strong>{safeName}</strong>,</p>
              <p>für dein Urbanist-Konto wurde ein Zurücksetzen des Passworts angefordert.</p>
              <p style="margin: 24px 0;">
                <a href="{safeUrl}" style="display: inline-block; padding: 10px 18px; background: #2563eb; color: #ffffff; text-decoration: none; border-radius: 8px; font-weight: 600;">
                  Neues Passwort festlegen
                </a>
              </p>
              <p style="font-size: 13px; color: #475569;">Alternativ kannst du diesen Link direkt im Browser öffnen:<br/>
                <a href="{safeUrl}">{safeUrl}</a>
              </p>
              <p style="font-size: 12px; color: #64748b; margin-top: 24px;">
                Gültig bis {WebUtility.HtmlEncode(expiresText)}. Falls du dies nicht angefordert hast, ignoriere diese Nachricht.
              </p>
            </body>
            </html>
            """;

        return Enqueue(db, toEmail, displayName, subject, htmlBody, textBody);
    }

    public EmailOutboxMessage EnqueueCommentDigest(
        EaToolDbContext db,
        string toEmail,
        string toDisplayName,
        Guid projectId,
        string projectName,
        IReadOnlyList<CommentDigestItem> items)
    {
        var baseUrl = (_configuration["App:PublicBaseUrl"] ?? "http://localhost:8080").TrimEnd('/');

        string BuildTargetUrl(CommentDigestItem item) =>
            $"{baseUrl}/projects/{projectId:D}?commentTargetType={Uri.EscapeDataString(item.TargetType)}&commentTargetId={item.TargetId:D}";

        var projectUrl = items.Count == 1
            ? BuildTargetUrl(items[0])
            : $"{baseUrl}/projects/{projectId:D}";

        string TargetTypeDe(string targetType) => targetType switch
        {
            CommentTargetTypes.View => "View",
            CommentTargetTypes.Element => "Element",
            CommentTargetTypes.Relationship => "Beziehung",
            _ => targetType
        };

        string ReasonDe(string reason) => reason == CommentNotificationReasons.Mention
            ? "Erwähnung (@)"
            : "Antwort im Thread";

        var subject = items.Count == 1
            ? (items[0].Reason == CommentNotificationReasons.Mention
                ? $"Urbanist – {items[0].AuthorDisplayName} hat dich in „{projectName}“ erwähnt"
                : $"Urbanist – Neue Antwort von {items[0].AuthorDisplayName} in „{projectName}“")
            : $"Urbanist – {items.Count} neue Kommentar-Benachrichtigungen in „{projectName}“";

        var textLines = new List<string>
        {
            $"Hallo {toDisplayName},",
            string.Empty,
            items.Count == 1
                ? $"es gibt eine neue Kommentar-Benachrichtigung im Workspace „{projectName}“:"
                : $"es gibt {items.Count} gebündelte Kommentar-Benachrichtigungen im Workspace „{projectName}“:",
            string.Empty
        };

        var htmlCards = new List<string>(items.Count);

        foreach (var item in items)
        {
            var typeLabel = TargetTypeDe(item.TargetType);
            var reasonLabel = ReasonDe(item.Reason);
            var timestamp = item.CreatedAtUtc.ToString("yyyy-MM-dd HH:mm 'UTC'");
            var itemUrl = BuildTargetUrl(item);

            textLines.Add($"[{reasonLabel}] {typeLabel}: {item.TargetLabel}");
            textLines.Add($"Von {item.AuthorDisplayName} ({timestamp}):");
            textLines.Add(item.Body);
            textLines.Add($"Direkt öffnen: {itemUrl}");
            textLines.Add(string.Empty);

            var badgeBg = item.Reason == CommentNotificationReasons.Mention ? "#fef3c7" : "#e0f2fe";
            var badgeColor = item.Reason == CommentNotificationReasons.Mention ? "#b45309" : "#0369a1";

            var safeBodyHtml = WebUtility.HtmlEncode(item.Body).Replace("\r\n", "\n").Replace("\n", "<br/>");

            htmlCards.Add($"""
                <div style="border: 1px solid #e2e8f0; border-radius: 8px; padding: 14px 16px; margin-bottom: 12px; background: #ffffff;">
                  <div style="margin-bottom: 6px; font-size: 12px;">
                    <span style="display: inline-block; padding: 2px 8px; border-radius: 999px; background: {badgeBg}; color: {badgeColor}; font-weight: 700;">
                      {WebUtility.HtmlEncode(reasonLabel)}
                    </span>
                    <span style="color: #64748b; margin-left: 6px;">
                      {WebUtility.HtmlEncode(typeLabel)}: <strong style="color: #0f172a;">{WebUtility.HtmlEncode(item.TargetLabel)}</strong>
                    </span>
                  </div>
                  <div style="font-size: 12px; color: #475569; margin-bottom: 8px;">
                    <strong>{WebUtility.HtmlEncode(item.AuthorDisplayName)}</strong> · {WebUtility.HtmlEncode(timestamp)}
                  </div>
                  <div style="font-size: 13.5px; color: #0f172a; background: #f8fafc; border-left: 3px solid #cbd5e1; padding: 8px 12px; border-radius: 4px; margin-bottom: 8px;">
                    {safeBodyHtml}
                  </div>
                  <a href="{WebUtility.HtmlEncode(itemUrl)}" style="font-size: 12.5px; color: #0284c7; text-decoration: none; font-weight: 600;">
                    Kommentar im Workspace öffnen →
                  </a>
                </div>
                """);
        }

        textLines.Add($"Workspace öffnen: {projectUrl}");

        var safeName = WebUtility.HtmlEncode(toDisplayName);
        var safeProject = WebUtility.HtmlEncode(projectName);
        var safeProjectUrl = WebUtility.HtmlEncode(projectUrl);
        var intro = items.Count == 1
            ? $"Es gibt eine neue Kommentar-Benachrichtigung im Workspace <strong>{safeProject}</strong>:"
            : $"Es gibt <strong>{items.Count} gebündelte Kommentar-Benachrichtigungen</strong> im Workspace <strong>{safeProject}</strong>:";

        var htmlBody = $"""
            <!doctype html>
            <html lang="de">
            <body style="font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif; color: #1e293b; line-height: 1.5; max-width: 600px; margin: 0 auto; padding: 24px; background: #f8fafc;">
              <h2 style="margin: 0 0 8px; color: #0f172a;">Neue Kommentare in {safeProject}</h2>
              <p style="margin: 0 0 18px;">Hallo <strong>{safeName}</strong>,<br/>{intro}</p>
              {string.Join("\n", htmlCards)}
              <p style="margin: 22px 0 0;">
                <a href="{safeProjectUrl}" style="display: inline-block; padding: 10px 18px; background: #0284c7; color: #ffffff; text-decoration: none; border-radius: 8px; font-weight: 600;">
                  Workspace in Urbanist öffnen
                </a>
              </p>
            </body>
            </html>
            """;

        return Enqueue(db, toEmail, toDisplayName, subject, htmlBody, string.Join("\n", textLines));
    }

    public void NotifyWorker() => _signal.Notify();
}

public sealed record CommentDigestItem(
    Guid CommentId,
    string TargetType,
    Guid TargetId,
    string TargetLabel,
    string Reason,
    string AuthorDisplayName,
    string Body,
    DateTime CreatedAtUtc);
