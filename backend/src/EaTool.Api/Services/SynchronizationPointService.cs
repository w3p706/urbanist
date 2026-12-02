using System.Globalization;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services.Governance;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services;

public enum SyncPointOutcome
{
    Ok,
    Created,
    NoContent,
    BadRequest,
    Forbidden,
    NotFound,
    Conflict
}

public sealed record SyncPointResult(SyncPointOutcome Outcome, SynchronizationPointDto? Value = null, string? Error = null)
{
    public bool Success => Outcome is SyncPointOutcome.Ok or SyncPointOutcome.Created or SyncPointOutcome.NoContent;

    public static SyncPointResult Ok(SynchronizationPointDto dto) => new(SyncPointOutcome.Ok, dto);
    public static SyncPointResult Created(SynchronizationPointDto dto) => new(SyncPointOutcome.Created, dto);
    public static SyncPointResult Deleted() => new(SyncPointOutcome.NoContent);
    public static SyncPointResult Bad(string message) => new(SyncPointOutcome.BadRequest, null, message);
    public static SyncPointResult Forbidden(string message) => new(SyncPointOutcome.Forbidden, null, message);
    public static SyncPointResult NotFound(string message) => new(SyncPointOutcome.NotFound, null, message);
}

/// <summary>
/// Business logic for synchronization points on ArchiMate Implementation Events and their acceptance criteria.
/// Shared by the REST controller, the AI model chat tools and the MCP server.
/// Master data (plateau transition, target date, approver, event title) follows the package authority of the event;
/// acceptance criteria may be maintained by every project editor (cross-team cutover acceptance).
/// </summary>
public sealed class SynchronizationPointService
{
    public const int MaxConditionLength = 1000;
    public const int MaxNameLength = 200;
    public const int MaxAcceptanceNoteLength = 2000;

    private readonly EaToolDbContext _db;
    private readonly ProjectAccessService _accessService;
    private readonly OwnershipService _ownership;
    private readonly CollaborationNotifier _notifier;
    private readonly TimeProvider _timeProvider;

    public SynchronizationPointService(
        EaToolDbContext db,
        ProjectAccessService accessService,
        OwnershipService ownership,
        CollaborationNotifier notifier,
        TimeProvider timeProvider)
    {
        _db = db;
        _accessService = accessService;
        _ownership = ownership;
        _notifier = notifier;
        _timeProvider = timeProvider;
    }

    // ------------------------------------------------------------------
    // Read
    // ------------------------------------------------------------------

    public async Task<IReadOnlyList<SynchronizationPointDto>> GetForProjectAsync(Guid projectId, CancellationToken ct = default) =>
        await LoadDtosAsync(projectId, null, ct);

    public async Task<SynchronizationPointDto?> GetForElementAsync(Guid projectId, Guid elementId, CancellationToken ct = default) =>
        (await LoadDtosAsync(projectId, elementId, ct)).FirstOrDefault();

    private async Task<List<SynchronizationPointDto>> LoadDtosAsync(Guid projectId, Guid? elementId, CancellationToken ct)
    {
        var query = _db.SynchronizationPoints
            .AsNoTracking()
            .AsSplitQuery()
            .Include(s => s.Element)
            .Include(s => s.SourcePlateauElement)
            .Include(s => s.TargetPlateauElement)
            .Include(s => s.ApproverUser)
            .Include(s => s.UpdatedByUser)
            .Include(s => s.Criteria).ThenInclude(c => c.ResponsibleTeam)
            .Include(s => s.Criteria).ThenInclude(c => c.ResponsibleUser)
            .Include(s => s.Criteria).ThenInclude(c => c.DeliverableElement)
            .Include(s => s.Criteria).ThenInclude(c => c.ConfirmedByUser)
            .Where(s => s.ProjectId == projectId);

        if (elementId.HasValue)
        {
            query = query.Where(s => s.ElementId == elementId.Value);
        }

        var items = await query.ToListAsync(ct);
        return items
            .OrderBy(s => s.TargetDate ?? DateOnly.MaxValue)
            .ThenBy(s => s.Element?.Title, StringComparer.OrdinalIgnoreCase)
            .Select(ToDto)
            .ToList();
    }

    public static SynchronizationPointDto ToDto(SynchronizationPoint s) => new(
        s.Id,
        s.ProjectId,
        s.ElementId,
        s.Element?.Title ?? string.Empty,
        s.SourcePlateauElementId,
        s.SourcePlateauElement?.Title ?? string.Empty,
        s.TargetPlateauElementId,
        s.TargetPlateauElement?.Title ?? string.Empty,
        s.TargetDate,
        s.ApproverUserId,
        s.ApproverUser?.DisplayName,
        s.ApproverName,
        s.Criteria
            .OrderBy(c => c.SortOrder)
            .ThenBy(c => c.CreatedAt)
            .Select(c => new SynchronizationPointCriterionDto(
                c.Id,
                c.SynchronizationPointId,
                c.Condition,
                c.ResponsibleTeamId,
                c.ResponsibleTeam?.Name,
                c.ResponsibleUserId,
                c.ResponsibleUser?.DisplayName,
                c.ResponsibleName,
                c.DeliverableElementId,
                c.DeliverableElement?.Title,
                c.AcceptanceNote,
                c.IsFulfilled,
                c.ConfirmedAt,
                c.ConfirmedByUserId,
                c.IsFulfilled
                    ? c.ConfirmedByUser?.DisplayName ?? (string.IsNullOrEmpty(c.ConfirmedByDisplayNameSnapshot) ? null : c.ConfirmedByDisplayNameSnapshot)
                    : null,
                c.SortOrder,
                c.CreatedAt,
                c.UpdatedAt))
            .ToList(),
        s.CreatedAt,
        s.UpdatedAt,
        s.UpdatedByUser?.DisplayName);

    // ------------------------------------------------------------------
    // Synchronization point master data (package authority)
    // ------------------------------------------------------------------

    public async Task<SyncPointResult> UpsertAsync(
        Guid projectId,
        Guid elementId,
        UpsertSynchronizationPointRequest request,
        ProjectAccessResult access,
        CancellationToken ct = default)
    {
        var element = await _db.AuthoredElements
            .SingleOrDefaultAsync(e => e.Id == elementId && e.ProjectId == projectId, ct);
        if (element is null)
        {
            return SyncPointResult.NotFound("Element wurde im Workspace nicht gefunden.");
        }

        if (!string.Equals(element.ElementType, ElementTypes.ArchiMateImplementationEvent, StringComparison.Ordinal))
        {
            return SyncPointResult.Bad("Synchronisationspunkte können nur an einem ArchiMate Implementation Event erfasst werden.");
        }

        var authorityError = await CheckPackageAuthorityAsync(projectId, element.PackageId, access, ct);
        if (authorityError is not null)
        {
            return authorityError;
        }

        if (request.SourcePlateauElementId == Guid.Empty || request.TargetPlateauElementId == Guid.Empty)
        {
            return SyncPointResult.Bad("Ausgangs- und Zielplateau sind Pflichtangaben.");
        }

        if (request.SourcePlateauElementId == request.TargetPlateauElementId)
        {
            return SyncPointResult.Bad("Ausgangs- und Zielplateau müssen unterschiedlich sein.");
        }

        var plateauIds = new[] { request.SourcePlateauElementId, request.TargetPlateauElementId };
        var plateauCount = await _db.AuthoredElements
            .AsNoTracking()
            .CountAsync(e => e.ProjectId == projectId &&
                             plateauIds.Contains(e.Id) &&
                             e.ElementType == ElementTypes.ArchiMatePlateau, ct);
        if (plateauCount != 2)
        {
            return SyncPointResult.Bad("Ausgangs- und Zielplateau müssen ArchiMate-Plateaus dieses Workspaces sein.");
        }

        if (!TryParseTargetDate(request.TargetDate, out var targetDate))
        {
            return SyncPointResult.Bad("Ungültiger Solltermin. Erwartet wird ein Datum im Format JJJJ-MM-TT.");
        }

        var approverName = (request.ApproverName ?? string.Empty).Trim();
        if (request.ApproverUserId.HasValue && approverName.Length > 0)
        {
            return SyncPointResult.Bad("Bitte entweder ein Workspace-Mitglied oder einen Freitextnamen als abnahmeverantwortliche Person angeben, nicht beides.");
        }

        if (approverName.Length > MaxNameLength)
        {
            return SyncPointResult.Bad($"Der Name der abnahmeverantwortlichen Person darf höchstens {MaxNameLength} Zeichen lang sein.");
        }

        var existing = await _db.SynchronizationPoints
            .SingleOrDefaultAsync(s => s.ElementId == elementId && s.ProjectId == projectId, ct);

        if (request.ApproverUserId.HasValue && request.ApproverUserId != existing?.ApproverUserId)
        {
            if (!await IsAssignableUserAsync(projectId, request.ApproverUserId.Value, ct))
            {
                return SyncPointResult.Bad("Als abnahmeverantwortliche Person können nur aktive Mitglieder der am Workspace beteiligten Teams ausgewählt werden.");
            }
        }

        var titleChanged = false;
        if (request.Title is not null)
        {
            var newTitle = request.Title.Trim();
            if (newTitle.Length == 0)
            {
                return SyncPointResult.Bad("Der Titel des Implementation Event darf nicht leer sein.");
            }

            if (!string.Equals(newTitle, element.Title, StringComparison.Ordinal))
            {
                element.Title = newTitle;
                titleChanged = true;
            }
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var created = existing is null;
        if (existing is null)
        {
            existing = new SynchronizationPoint
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                ElementId = elementId,
                CreatedAt = now
            };
            _db.SynchronizationPoints.Add(existing);
        }

        existing.SourcePlateauElementId = request.SourcePlateauElementId;
        existing.TargetPlateauElementId = request.TargetPlateauElementId;
        existing.TargetDate = targetDate;
        existing.ApproverUserId = request.ApproverUserId;
        existing.ApproverName = request.ApproverUserId.HasValue ? string.Empty : approverName;
        existing.UpdatedAt = now;
        existing.UpdatedByUserId = access.UserId == Guid.Empty ? null : access.UserId;

        if (titleChanged)
        {
            element.UpdatedAt = now;
        }

        await _db.SaveChangesAsync(ct);

        if (titleChanged)
        {
            var updatedElement = await _db.AuthoredElements
                .AsNoTracking()
                .Include(e => e.Tags)
                .Include(e => e.LastReviewedByUser)
                .Include(e => e.OwnerUser)
                .SingleAsync(e => e.Id == elementId, ct);
            await _notifier.ElementUpdatedAsync(projectId, updatedElement.ToDto(), ct);
        }

        var dto = await BroadcastUpdatedAsync(projectId, elementId, ct);
        return created ? SyncPointResult.Created(dto) : SyncPointResult.Ok(dto);
    }

    public async Task<SyncPointResult> DeleteAsync(
        Guid projectId,
        Guid elementId,
        ProjectAccessResult access,
        CancellationToken ct = default)
    {
        var syncPoint = await _db.SynchronizationPoints
            .Include(s => s.Criteria)
            .Include(s => s.Element)
            .SingleOrDefaultAsync(s => s.ElementId == elementId && s.ProjectId == projectId, ct);
        if (syncPoint is null)
        {
            return SyncPointResult.NotFound("Für dieses Element ist kein Synchronisationspunkt erfasst.");
        }

        var authorityError = await CheckPackageAuthorityAsync(projectId, syncPoint.Element!.PackageId, access, ct);
        if (authorityError is not null)
        {
            return authorityError;
        }

        _db.SynchronizationPointCriteria.RemoveRange(syncPoint.Criteria);
        _db.SynchronizationPoints.Remove(syncPoint);
        await _db.SaveChangesAsync(ct);

        await _notifier.SynchronizationPointDeletedAsync(
            projectId,
            new SynchronizationPointDeletedEventDto(syncPoint.Id, elementId, projectId),
            ct);
        return SyncPointResult.Deleted();
    }

    // ------------------------------------------------------------------
    // Acceptance criteria (every project editor)
    // ------------------------------------------------------------------

    public async Task<SyncPointResult> AddCriterionAsync(
        Guid projectId,
        Guid elementId,
        CreateSynchronizationPointCriterionRequest request,
        ProjectAccessResult access,
        CancellationToken ct = default)
    {
        if (!access.CanEdit)
        {
            return SyncPointResult.Forbidden("Nur Editoren können Abnahmekriterien pflegen.");
        }

        var syncPoint = await _db.SynchronizationPoints
            .Include(s => s.Criteria)
            .SingleOrDefaultAsync(s => s.ElementId == elementId && s.ProjectId == projectId, ct);
        if (syncPoint is null)
        {
            return SyncPointResult.NotFound("Für dieses Element ist kein Synchronisationspunkt erfasst.");
        }

        var condition = (request.Condition ?? string.Empty).Trim();
        var conditionError = ValidateCondition(condition);
        if (conditionError is not null)
        {
            return SyncPointResult.Bad(conditionError);
        }

        var responsibleName = (request.ResponsibleName ?? string.Empty).Trim();
        var responsibilityError = await ValidateResponsibilityAsync(
            projectId, request.ResponsibleTeamId, request.ResponsibleUserId, responsibleName, ct);
        if (responsibilityError is not null)
        {
            return SyncPointResult.Bad(responsibilityError);
        }

        var deliverableError = await ValidateDeliverableAsync(projectId, request.DeliverableElementId, ct);
        if (deliverableError is not null)
        {
            return SyncPointResult.Bad(deliverableError);
        }

        var note = (request.AcceptanceNote ?? string.Empty).Trim();
        if (note.Length > MaxAcceptanceNoteLength)
        {
            return SyncPointResult.Bad($"Die Abnahmenotiz darf höchstens {MaxAcceptanceNoteLength} Zeichen lang sein.");
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var criterion = new SynchronizationPointCriterion
        {
            Id = Guid.NewGuid(),
            SynchronizationPointId = syncPoint.Id,
            ProjectId = projectId,
            Condition = condition,
            ResponsibleTeamId = request.ResponsibleTeamId,
            ResponsibleUserId = request.ResponsibleUserId,
            ResponsibleName = responsibleName,
            DeliverableElementId = request.DeliverableElementId,
            AcceptanceNote = note,
            SortOrder = syncPoint.Criteria.Count == 0 ? 0 : syncPoint.Criteria.Max(c => c.SortOrder) + 1,
            CreatedAt = now,
            UpdatedAt = now
        };
        _db.SynchronizationPointCriteria.Add(criterion);
        Touch(syncPoint, access, now);
        await _db.SaveChangesAsync(ct);

        return SyncPointResult.Created(await BroadcastUpdatedAsync(projectId, elementId, ct));
    }

    public async Task<SyncPointResult> PatchCriterionAsync(
        Guid projectId,
        Guid elementId,
        Guid criterionId,
        PatchSynchronizationPointCriterionRequest request,
        ProjectAccessResult access,
        CancellationToken ct = default)
    {
        var (syncPoint, criterion, error) = await LoadCriterionForEditAsync(projectId, elementId, criterionId, access, ct);
        if (error is not null)
        {
            return error;
        }

        if (request.Condition is not null)
        {
            var condition = request.Condition.Trim();
            var conditionError = ValidateCondition(condition);
            if (conditionError is not null)
            {
                return SyncPointResult.Bad(conditionError);
            }
            criterion!.Condition = condition;
        }

        if (request.ResponsibilitySpecified)
        {
            var teamId = request.ResponsibleTeamIdSpecified ? request.ResponsibleTeamId : null;
            var userId = request.ResponsibleUserIdSpecified ? request.ResponsibleUserId : null;
            var name = request.ResponsibleNameSpecified ? (request.ResponsibleName ?? string.Empty).Trim() : string.Empty;
            var responsibilityError = await ValidateResponsibilityAsync(projectId, teamId, userId, name, ct,
                skipUserCheckFor: criterion!.ResponsibleUserId,
                skipTeamCheckFor: criterion.ResponsibleTeamId);
            if (responsibilityError is not null)
            {
                return SyncPointResult.Bad(responsibilityError);
            }
            criterion.ResponsibleTeamId = teamId;
            criterion.ResponsibleUserId = userId;
            criterion.ResponsibleName = name;
        }

        if (request.DeliverableElementIdSpecified)
        {
            var deliverableError = await ValidateDeliverableAsync(projectId, request.DeliverableElementId, ct);
            if (deliverableError is not null)
            {
                return SyncPointResult.Bad(deliverableError);
            }
            criterion!.DeliverableElementId = request.DeliverableElementId;
        }

        if (request.AcceptanceNoteSpecified)
        {
            var note = (request.AcceptanceNote ?? string.Empty).Trim();
            if (note.Length > MaxAcceptanceNoteLength)
            {
                return SyncPointResult.Bad($"Die Abnahmenotiz darf höchstens {MaxAcceptanceNoteLength} Zeichen lang sein.");
            }
            criterion!.AcceptanceNote = note;
        }

        if (request.SortOrder.HasValue)
        {
            criterion!.SortOrder = request.SortOrder.Value;
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        criterion!.UpdatedAt = now;
        Touch(syncPoint!, access, now);
        await _db.SaveChangesAsync(ct);

        return SyncPointResult.Ok(await BroadcastUpdatedAsync(projectId, elementId, ct));
    }

    public async Task<SyncPointResult> ConfirmCriterionAsync(
        Guid projectId,
        Guid elementId,
        Guid criterionId,
        ConfirmSynchronizationPointCriterionRequest request,
        ProjectAccessResult access,
        CancellationToken ct = default)
    {
        var (syncPoint, criterion, error) = await LoadCriterionForEditAsync(projectId, elementId, criterionId, access, ct);
        if (error is not null)
        {
            return error;
        }

        if (request.AcceptanceNote is not null)
        {
            var note = request.AcceptanceNote.Trim();
            if (note.Length > MaxAcceptanceNoteLength)
            {
                return SyncPointResult.Bad($"Die Abnahmenotiz darf höchstens {MaxAcceptanceNoteLength} Zeichen lang sein.");
            }
            criterion!.AcceptanceNote = note;
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (request.IsFulfilled)
        {
            if (!criterion!.IsFulfilled)
            {
                var displayName = await _db.Users
                    .AsNoTracking()
                    .Where(u => u.Id == access.UserId)
                    .Select(u => u.DisplayName)
                    .SingleOrDefaultAsync(ct) ?? string.Empty;

                criterion.IsFulfilled = true;
                criterion.ConfirmedAt = now;
                criterion.ConfirmedByUserId = access.UserId == Guid.Empty ? null : access.UserId;
                criterion.ConfirmedByDisplayNameSnapshot = displayName.Length > MaxNameLength ? displayName[..MaxNameLength] : displayName;
            }
        }
        else
        {
            criterion!.IsFulfilled = false;
            criterion.ConfirmedAt = null;
            criterion.ConfirmedByUserId = null;
            criterion.ConfirmedByDisplayNameSnapshot = string.Empty;
        }

        criterion.UpdatedAt = now;
        Touch(syncPoint!, access, now);
        await _db.SaveChangesAsync(ct);

        return SyncPointResult.Ok(await BroadcastUpdatedAsync(projectId, elementId, ct));
    }

    public async Task<SyncPointResult> DeleteCriterionAsync(
        Guid projectId,
        Guid elementId,
        Guid criterionId,
        ProjectAccessResult access,
        CancellationToken ct = default)
    {
        var (syncPoint, criterion, error) = await LoadCriterionForEditAsync(projectId, elementId, criterionId, access, ct);
        if (error is not null)
        {
            return error;
        }

        _db.SynchronizationPointCriteria.Remove(criterion!);
        Touch(syncPoint!, access, _timeProvider.GetUtcNow().UtcDateTime);
        await _db.SaveChangesAsync(ct);

        return SyncPointResult.Ok(await BroadcastUpdatedAsync(projectId, elementId, ct));
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    public static bool TryParseTargetDate(string? raw, out DateOnly? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return true;
        }

        if (DateOnly.TryParseExact(raw.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            value = parsed;
            return true;
        }

        return false;
    }

    private async Task<SyncPointResult?> CheckPackageAuthorityAsync(
        Guid projectId,
        Guid packageId,
        ProjectAccessResult access,
        CancellationToken ct)
    {
        if (!access.CanEdit)
        {
            return SyncPointResult.Forbidden("Nur Editoren können Synchronisationspunkte pflegen.");
        }

        if (access.IsProjectOwnerEditor)
        {
            return null;
        }

        var owners = await _accessService.ResolveEffectivePackageOwnersAsync(projectId, ct);
        return access.CanEditPackageOwner(owners.GetValueOrDefault(packageId))
            ? null
            : SyncPointResult.Forbidden("Dieses Implementation Event wird von einer anderen Abteilung gepflegt. Abnahmekriterien kannst du dennoch ergänzen und bestätigen.");
    }

    private async Task<(SynchronizationPoint? SyncPoint, SynchronizationPointCriterion? Criterion, SyncPointResult? Error)> LoadCriterionForEditAsync(
        Guid projectId,
        Guid elementId,
        Guid criterionId,
        ProjectAccessResult access,
        CancellationToken ct)
    {
        if (!access.CanEdit)
        {
            return (null, null, SyncPointResult.Forbidden("Nur Editoren können Abnahmekriterien pflegen."));
        }

        var syncPoint = await _db.SynchronizationPoints
            .SingleOrDefaultAsync(s => s.ElementId == elementId && s.ProjectId == projectId, ct);
        if (syncPoint is null)
        {
            return (null, null, SyncPointResult.NotFound("Für dieses Element ist kein Synchronisationspunkt erfasst."));
        }

        var criterion = await _db.SynchronizationPointCriteria
            .SingleOrDefaultAsync(c => c.Id == criterionId && c.SynchronizationPointId == syncPoint.Id, ct);
        return criterion is null
            ? (null, null, SyncPointResult.NotFound("Abnahmekriterium wurde nicht gefunden."))
            : (syncPoint, criterion, null);
    }

    private static void Touch(SynchronizationPoint syncPoint, ProjectAccessResult access, DateTime now)
    {
        syncPoint.UpdatedAt = now;
        syncPoint.UpdatedByUserId = access.UserId == Guid.Empty ? null : access.UserId;
    }

    private static string? ValidateCondition(string condition)
    {
        if (condition.Length == 0)
        {
            return "Die prüfbare Bedingung ist eine Pflichtangabe.";
        }

        return condition.Length > MaxConditionLength
            ? $"Die prüfbare Bedingung darf höchstens {MaxConditionLength} Zeichen lang sein."
            : null;
    }

    private async Task<string?> ValidateResponsibilityAsync(
        Guid projectId,
        Guid? teamId,
        Guid? userId,
        string name,
        CancellationToken ct,
        Guid? skipUserCheckFor = null,
        Guid? skipTeamCheckFor = null)
    {
        var specified = (teamId.HasValue ? 1 : 0) + (userId.HasValue ? 1 : 0) + (name.Length > 0 ? 1 : 0);
        if (specified > 1)
        {
            return "Bitte als Verantwortung entweder ein Team, ein Workspace-Mitglied oder einen Freitext angeben, nicht mehrere.";
        }

        if (name.Length > MaxNameLength)
        {
            return $"Die Verantwortung darf höchstens {MaxNameLength} Zeichen lang sein.";
        }

        if (teamId.HasValue && teamId != skipTeamCheckFor)
        {
            var teams = await _accessService.GetParticipatingTeamIdsAsync(projectId, ct);
            if (!teams.Contains(teamId.Value))
            {
                return "Als zuständiges Team können nur am Workspace beteiligte Teams ausgewählt werden.";
            }
        }

        if (userId.HasValue && userId != skipUserCheckFor && !await IsAssignableUserAsync(projectId, userId.Value, ct))
        {
            return "Als zuständige Person können nur aktive Mitglieder der am Workspace beteiligten Teams ausgewählt werden.";
        }

        return null;
    }

    private async Task<string?> ValidateDeliverableAsync(Guid projectId, Guid? deliverableId, CancellationToken ct)
    {
        if (!deliverableId.HasValue)
        {
            return null;
        }

        var ok = await _db.AuthoredElements
            .AsNoTracking()
            .AnyAsync(e => e.Id == deliverableId.Value &&
                           e.ProjectId == projectId &&
                           e.ElementType == ElementTypes.ArchiMateDeliverable, ct);
        return ok ? null : "Der Verweis muss auf ein ArchiMate Deliverable dieses Workspaces zeigen.";
    }

    private async Task<bool> IsAssignableUserAsync(Guid projectId, Guid userId, CancellationToken ct) =>
        (await _ownership.GetAssignableOwnersAsync(projectId, ct)).Any(u => u.UserId == userId);

    /// <summary>Re-broadcasts the current state of the synchronization points attached to the given Implementation Events.</summary>
    public async Task BroadcastForElementsAsync(Guid projectId, IEnumerable<Guid> elementIds, CancellationToken ct = default)
    {
        foreach (var elementId in elementIds.Distinct())
        {
            var dto = await GetForElementAsync(projectId, elementId, ct);
            if (dto is not null)
            {
                await _notifier.SynchronizationPointUpdatedAsync(projectId, dto, ct);
            }
        }
    }

    private async Task<SynchronizationPointDto> BroadcastUpdatedAsync(Guid projectId, Guid elementId, CancellationToken ct)
    {
        var dto = (await LoadDtosAsync(projectId, elementId, ct)).Single();
        await _notifier.SynchronizationPointUpdatedAsync(projectId, dto, ct);
        return dto;
    }
}
