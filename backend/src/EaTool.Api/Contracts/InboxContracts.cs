namespace EaTool.Api.Contracts;

/// <summary>Counters for one tenant the user belongs to (bell badge + tenant menu).</summary>
public sealed record InboxTenantSummaryDto(
    Guid TenantId,
    string TenantName,
    int UnreadNotifications,
    int OpenTasks);

public sealed record InboxSummaryDto(IReadOnlyList<InboxTenantSummaryDto> Tenants);

/// <summary>
/// One inbox entry. <c>Kind</c> is <c>notification</c> (event, can be marked as read) or <c>task</c>
/// (state that disappears once done). <c>Type</c> is <c>Mention</c>, <c>ThreadReply</c>,
/// <c>AcceptanceCriterion</c> or <c>OverdueReviews</c>.
/// </summary>
public sealed record InboxItemDto(
    string Id,
    string Kind,
    string Type,
    Guid TenantId,
    Guid ProjectId,
    string ProjectName,
    string? TargetType,
    Guid? TargetId,
    string? TargetLabel,
    Guid? ActorUserId,
    string? ActorDisplayName,
    string? Excerpt,
    DateOnly? DueDate,
    int? Count,
    DateTime CreatedAt,
    bool IsRead);

public sealed record InboxPageDto(IReadOnlyList<InboxItemDto> Items, string? NextCursor);

/// <summary>SignalR payload <c>InboxItemsRead</c>: either explicit ids or "all in tenant".</summary>
public sealed record InboxItemsReadEventDto(IReadOnlyList<Guid>? Ids, Guid? TenantId, bool All);
