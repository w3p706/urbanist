using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services.Portfolio;

/// <summary>
/// Lifecycle planning dates and application succession ("Wird abgelöst durch" / "Löst ab").
/// Successions are stored once at the predecessor and projected bidirectionally.
/// </summary>
public sealed partial class PortfolioService
{
    public const int MaxSuccessionScopeLength = 500;

    internal static readonly string[] PlannedDateLabels =
    [
        "Geplanter Beginn der Einführung",
        "Geplanter Produktivstart",
        "Geplanter Beginn des Phase-outs",
        "Geplante Stilllegung"
    ];

    /// <summary>
    /// Validates that all set planned dates (introduction start, go-live, phase-out start, retirement)
    /// are monotonically non-decreasing. Same calendar day is allowed; unset dates are skipped.
    /// </summary>
    public static string? ValidatePlannedDatesOrder(IReadOnlyList<DateOnly?> planned)
    {
        for (var i = 0; i < planned.Count; i++)
        {
            if (!planned[i].HasValue) continue;
            for (var j = i + 1; j < planned.Count; j++)
            {
                if (planned[j].HasValue && planned[j]!.Value < planned[i]!.Value)
                {
                    return $"«{PlannedDateLabels[j]}» ({planned[j]:yyyy-MM-dd}) darf nicht vor «{PlannedDateLabels[i]}» ({planned[i]:yyyy-MM-dd}) liegen.";
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Returns true when adding the edge predecessor → successor would close a cycle,
    /// i.e. predecessor is reachable from successor over the given edges.
    /// </summary>
    public static bool HasSuccessionCycle(
        IEnumerable<(Guid Predecessor, Guid Successor)> existingEdges,
        Guid predecessorElementId,
        Guid successorElementId)
    {
        if (predecessorElementId == successorElementId) return true;

        var adjacency = existingEdges
            .GroupBy(e => e.Predecessor)
            .ToDictionary(g => g.Key, g => g.Select(e => e.Successor).ToList());

        var visited = new HashSet<Guid> { successorElementId };
        var queue = new Queue<Guid>();
        queue.Enqueue(successorElementId);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (current == predecessorElementId) return true;
            if (!adjacency.TryGetValue(current, out var next)) continue;
            foreach (var n in next)
            {
                if (visited.Add(n)) queue.Enqueue(n);
            }
        }

        return false;
    }

    internal sealed class SuccessionLookup
    {
        private readonly Dictionary<Guid, List<ApplicationSuccessionDto>> _bySuccessorOf = new();
        private readonly Dictionary<Guid, List<ApplicationSuccessionDto>> _byPredecessorOf = new();

        public void Add(ApplicationSuccessionDto dto)
        {
            if (!_bySuccessorOf.TryGetValue(dto.PredecessorElementId, out var s)) _bySuccessorOf[dto.PredecessorElementId] = s = [];
            s.Add(dto);
            if (!_byPredecessorOf.TryGetValue(dto.SuccessorElementId, out var p)) _byPredecessorOf[dto.SuccessorElementId] = p = [];
            p.Add(dto);
        }

        public IReadOnlyList<ApplicationSuccessionDto> SuccessorsOf(Guid elementId) =>
            _bySuccessorOf.GetValueOrDefault(elementId)?
                .OrderBy(d => d.SuccessorTitle, StringComparer.OrdinalIgnoreCase).ThenBy(d => d.Id).ToList()
            ?? [];

        public IReadOnlyList<ApplicationSuccessionDto> PredecessorsOf(Guid elementId) =>
            _byPredecessorOf.GetValueOrDefault(elementId)?
                .OrderBy(d => d.PredecessorTitle, StringComparer.OrdinalIgnoreCase).ThenBy(d => d.Id).ToList()
            ?? [];
    }

    internal async Task<SuccessionLookup> LoadSuccessionLookupAsync(
        Guid projectId,
        IReadOnlyList<ModelElement> allElements,
        IReadOnlyDictionary<Guid, string> packagePaths,
        Guid? onlyForElementId,
        CancellationToken ct)
    {
        var query = _db.ApplicationSuccessions
            .AsNoTracking()
            .Include(s => s.UpdatedByUser)
            .Where(s => s.ProjectId == projectId);
        if (onlyForElementId.HasValue)
        {
            var id = onlyForElementId.Value;
            query = query.Where(s => s.PredecessorElementId == id || s.SuccessorElementId == id);
        }

        var records = await query.ToListAsync(ct);
        var elementsById = allElements.ToDictionary(e => e.Id);
        var lookup = new SuccessionLookup();
        foreach (var r in records)
        {
            lookup.Add(ToSuccessionDto(r, elementsById, packagePaths));
        }
        return lookup;
    }

    private static ApplicationSuccessionDto ToSuccessionDto(
        ApplicationSuccessionRecord r,
        IReadOnlyDictionary<Guid, ModelElement> elementsById,
        IReadOnlyDictionary<Guid, string> packagePaths)
    {
        var pred = elementsById.GetValueOrDefault(r.PredecessorElementId);
        var succ = elementsById.GetValueOrDefault(r.SuccessorElementId);
        return new ApplicationSuccessionDto(
            Id: r.Id,
            PredecessorElementId: r.PredecessorElementId,
            PredecessorTitle: pred?.Title ?? string.Empty,
            PredecessorPackagePath: pred is null ? string.Empty : packagePaths.GetValueOrDefault(pred.PackageId, string.Empty),
            SuccessorElementId: r.SuccessorElementId,
            SuccessorTitle: succ?.Title ?? string.Empty,
            SuccessorPackagePath: succ is null ? string.Empty : packagePaths.GetValueOrDefault(succ.PackageId, string.Empty),
            Scope: r.Scope,
            CreatedAt: r.CreatedAt,
            UpdatedAt: r.UpdatedAt,
            UpdatedByDisplayName: r.UpdatedByUser?.DisplayName);
    }

    public async Task<PortfolioServiceResult<ApplicationPortfolioItemDto>> CreateApplicationSuccessionAsync(
        Guid projectId,
        Guid elementId,
        Guid userId,
        string userDisplayName,
        CreateApplicationSuccessionRequest request,
        ProjectAccessResult access,
        CancellationToken ct = default)
    {
        var (predecessor, error) = await LoadEditablePredecessorAsync(projectId, elementId, access, ct);
        if (error is not null) return error;

        var scope = (request.Scope ?? string.Empty).Trim();
        var validation = await ValidateSuccessionAsync(projectId, elementId, request.SuccessorElementId, scope, request.Justification, null, ct);
        if (validation.Error is not null) return validation.Error;

        var assessment = await _db.ApplicationAssessments
            .AsNoTracking()
            .SingleOrDefaultAsync(a => a.ProjectId == projectId && a.ElementId == elementId, ct);
        if (assessment?.RetiredWithoutSuccessor == true)
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Für eine Applikation mit «Ersatzloser Stilllegung» können keine Nachfolger erfasst werden. Setze die Nachfolge zuerst auf «Nachfolge offen».");
        }

        var (config, criteria) = await EnsureInitializedAsync(projectId, ct);
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var record = new ApplicationSuccessionRecord
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            PredecessorElementId = elementId,
            SuccessorElementId = request.SuccessorElementId,
            Scope = scope,
            CreatedAt = now,
            CreatedByUserId = userId,
            UpdatedAt = now,
            UpdatedByUserId = userId
        };
        _db.ApplicationSuccessions.Add(record);
        _db.PortfolioHistoryEntries.Add(new PortfolioHistoryEntry
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            ElementId = elementId,
            ElementTitleSnapshot = predecessor!.Title,
            ChangeType = PortfolioHistoryChangeTypes.SuccessionCreated,
            ChangedAt = now,
            ChangedByUserId = userId,
            ChangedByDisplayName = userDisplayName,
            Summary = $"Nachfolger zugeordnet: «{validation.SuccessorTitle}»" + (scope.Length > 0 ? $" ({scope})" : string.Empty),
            PreviousValueJson = "{}",
            NewValueJson = SerializeSuccession(record, validation.SuccessorTitle),
            Justification = NormalizeJustification(request.Justification)
        });

        await _db.SaveChangesAsync(ct);

        var itemDto = await BroadcastSuccessionChangeAsync(
            projectId, predecessor, [request.SuccessorElementId], config, criteria, access, userDisplayName, ct);
        return PortfolioServiceResult<ApplicationPortfolioItemDto>.Ok(itemDto);
    }

    public async Task<PortfolioServiceResult<ApplicationPortfolioItemDto>> PatchApplicationSuccessionAsync(
        Guid projectId,
        Guid elementId,
        Guid successionId,
        Guid userId,
        string userDisplayName,
        PatchApplicationSuccessionRequest request,
        ProjectAccessResult access,
        CancellationToken ct = default)
    {
        var (predecessor, error) = await LoadEditablePredecessorAsync(projectId, elementId, access, ct);
        if (error is not null) return error;

        var record = await _db.ApplicationSuccessions
            .SingleOrDefaultAsync(s => s.Id == successionId && s.ProjectId == projectId && s.PredecessorElementId == elementId, ct);
        if (record is null)
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status404NotFound,
                "Nachfolgezuordnung wurde für diese Applikation nicht gefunden.");
        }

        if (request.SuccessorElementIdSpecified && !request.SuccessorElementId.HasValue)
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Die Nachfolger-Applikation ist erforderlich.");
        }

        var nextSuccessorId = request.SuccessorElementIdSpecified ? request.SuccessorElementId!.Value : record.SuccessorElementId;
        var nextScope = request.ScopeSpecified ? (request.Scope ?? string.Empty).Trim() : record.Scope;

        var validation = await ValidateSuccessionAsync(projectId, elementId, nextSuccessorId, nextScope, request.Justification, record.Id, ct);
        if (validation.Error is not null) return validation.Error;

        var (config, criteria) = await EnsureInitializedAsync(projectId, ct);
        var previousSuccessorId = record.SuccessorElementId;
        var previousTitle = await _db.AuthoredElements.AsNoTracking()
            .Where(e => e.Id == previousSuccessorId).Select(e => e.Title).SingleOrDefaultAsync(ct) ?? string.Empty;
        var previousJson = SerializeSuccession(record, previousTitle);

        if (nextSuccessorId == record.SuccessorElementId && nextScope == record.Scope)
        {
            var unchanged = await BroadcastSuccessionChangeAsync(projectId, predecessor!, [], config, criteria, access, userDisplayName, ct, broadcast: false);
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Ok(unchanged);
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        record.SuccessorElementId = nextSuccessorId;
        record.Scope = nextScope;
        record.UpdatedAt = now;
        record.UpdatedByUserId = userId;

        _db.PortfolioHistoryEntries.Add(new PortfolioHistoryEntry
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            ElementId = elementId,
            ElementTitleSnapshot = predecessor!.Title,
            ChangeType = PortfolioHistoryChangeTypes.SuccessionUpdated,
            ChangedAt = now,
            ChangedByUserId = userId,
            ChangedByDisplayName = userDisplayName,
            Summary = $"Nachfolgezuordnung aktualisiert: «{validation.SuccessorTitle}»" + (nextScope.Length > 0 ? $" ({nextScope})" : string.Empty),
            PreviousValueJson = previousJson,
            NewValueJson = SerializeSuccession(record, validation.SuccessorTitle),
            Justification = NormalizeJustification(request.Justification)
        });

        await _db.SaveChangesAsync(ct);

        var affected = new HashSet<Guid> { previousSuccessorId, nextSuccessorId };
        var itemDto = await BroadcastSuccessionChangeAsync(projectId, predecessor, affected, config, criteria, access, userDisplayName, ct);
        return PortfolioServiceResult<ApplicationPortfolioItemDto>.Ok(itemDto);
    }

    public async Task<PortfolioServiceResult<ApplicationPortfolioItemDto>> DeleteApplicationSuccessionAsync(
        Guid projectId,
        Guid elementId,
        Guid successionId,
        Guid userId,
        string userDisplayName,
        string? justification,
        ProjectAccessResult access,
        CancellationToken ct = default)
    {
        var (predecessor, error) = await LoadEditablePredecessorAsync(projectId, elementId, access, ct);
        if (error is not null) return error;

        if (justification is { Length: > 2000 })
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Die Änderungsnotiz darf maximal 2000 Zeichen lang sein.");
        }

        var record = await _db.ApplicationSuccessions
            .SingleOrDefaultAsync(s => s.Id == successionId && s.ProjectId == projectId && s.PredecessorElementId == elementId, ct);
        if (record is null)
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status404NotFound,
                "Nachfolgezuordnung wurde für diese Applikation nicht gefunden.");
        }

        var (config, criteria) = await EnsureInitializedAsync(projectId, ct);
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var successorTitle = await _db.AuthoredElements.AsNoTracking()
            .Where(e => e.Id == record.SuccessorElementId).Select(e => e.Title).SingleOrDefaultAsync(ct) ?? string.Empty;

        _db.ApplicationSuccessions.Remove(record);
        _db.PortfolioHistoryEntries.Add(new PortfolioHistoryEntry
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            ElementId = elementId,
            ElementTitleSnapshot = predecessor!.Title,
            ChangeType = PortfolioHistoryChangeTypes.SuccessionDeleted,
            ChangedAt = now,
            ChangedByUserId = userId,
            ChangedByDisplayName = userDisplayName,
            Summary = $"Nachfolgezuordnung entfernt: «{successorTitle}»",
            PreviousValueJson = SerializeSuccession(record, successorTitle),
            NewValueJson = "{}",
            Justification = NormalizeJustification(justification)
        });

        await _db.SaveChangesAsync(ct);

        var itemDto = await BroadcastSuccessionChangeAsync(
            projectId, predecessor, [record.SuccessorElementId], config, criteria, access, userDisplayName, ct);
        return PortfolioServiceResult<ApplicationPortfolioItemDto>.Ok(itemDto);
    }

    /// <summary>
    /// Re-broadcasts the portfolio items of the given application elements (e.g. surviving succession
    /// counterparts after an element was deleted). Unknown or non-application ids are skipped.
    /// </summary>
    public async Task BroadcastApplicationItemsAsync(
        Guid projectId,
        IEnumerable<Guid> elementIds,
        ProjectAccessResult access,
        string actingUserDisplayName,
        CancellationToken ct = default)
    {
        var ids = elementIds.Distinct().ToList();
        if (ids.Count == 0) return;

        var (config, criteria) = await EnsureInitializedAsync(projectId, ct);
        var elements = await _db.AuthoredElements.AsNoTracking()
            .Where(e => e.ProjectId == projectId && ids.Contains(e.Id) && e.ElementType == ElementTypes.ArchiMateApplicationComponent)
            .ToListAsync(ct);
        foreach (var el in elements)
        {
            var assessment = await LoadAssessmentAsync(projectId, el.Id, ct);
            var dto = await BuildSingleItemAsync(projectId, el, assessment, config, criteria, access, actingUserDisplayName, ct);
            await _notifier.PortfolioAssessmentUpdatedAsync(projectId, new PortfolioAssessmentUpdatedEventDto(projectId, dto), ct);
        }
    }

    private async Task<ApplicationPortfolioItemDto> BroadcastSuccessionChangeAsync(
        Guid projectId,
        ModelElement predecessor,
        IEnumerable<Guid> affectedSuccessorIds,
        PortfolioConfig config,
        IReadOnlyList<PortfolioCriterion> criteria,
        ProjectAccessResult access,
        string userDisplayName,
        CancellationToken ct,
        bool broadcast = true)
    {
        var assessment = await LoadAssessmentAsync(projectId, predecessor.Id, ct);
        var itemDto = await BuildSingleItemAsync(projectId, predecessor, assessment, config, criteria, access, userDisplayName, ct);
        if (!broadcast) return itemDto;

        await _notifier.PortfolioAssessmentUpdatedAsync(projectId, new PortfolioAssessmentUpdatedEventDto(projectId, itemDto), ct);
        await BroadcastApplicationItemsAsync(
            projectId,
            affectedSuccessorIds.Where(id => id != predecessor.Id),
            access,
            userDisplayName,
            ct);
        return itemDto;
    }

    private async Task<(ModelElement? Element, PortfolioServiceResult<ApplicationPortfolioItemDto>? Error)> LoadEditablePredecessorAsync(
        Guid projectId,
        Guid elementId,
        ProjectAccessResult access,
        CancellationToken ct)
    {
        var element = await _db.AuthoredElements
            .AsNoTracking()
            .SingleOrDefaultAsync(e => e.Id == elementId && e.ProjectId == projectId, ct);
        if (element is null)
        {
            return (null, PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status404NotFound,
                "Applikation wurde im Workspace nicht gefunden."));
        }

        if (!string.Equals(element.ElementType, ElementTypes.ArchiMateApplicationComponent, StringComparison.Ordinal))
        {
            return (null, PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Nachfolgezuordnungen sind nur für Elemente vom Typ ArchiMate Application Component möglich."));
        }

        if (!await _accessService.CanEditEntityContentAsync(access, projectId, element.PackageId, element.OwnerUserId, ct))
        {
            return (null, PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status403Forbidden,
                "Keine Schreibberechtigung für das Abteilungs-Package dieser Applikation."));
        }

        return (element, null);
    }

    private async Task<(PortfolioServiceResult<ApplicationPortfolioItemDto>? Error, string SuccessorTitle)> ValidateSuccessionAsync(
        Guid projectId,
        Guid predecessorElementId,
        Guid successorElementId,
        string scope,
        string? justification,
        Guid? excludeSuccessionId,
        CancellationToken ct)
    {
        static PortfolioServiceResult<ApplicationPortfolioItemDto> Bad(string message) =>
            PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(StatusCodes.Status400BadRequest, message);

        if (successorElementId == Guid.Empty)
        {
            return (Bad("Die Nachfolger-Applikation ist erforderlich."), string.Empty);
        }

        if (successorElementId == predecessorElementId)
        {
            return (Bad("Eine Applikation kann nicht ihr eigener Nachfolger sein."), string.Empty);
        }

        if (scope.Length > MaxSuccessionScopeLength)
        {
            return (Bad($"Der übernommene Aufgabenbereich darf maximal {MaxSuccessionScopeLength} Zeichen lang sein."), string.Empty);
        }

        if (justification is { Length: > 2000 })
        {
            return (Bad("Die Änderungsnotiz darf maximal 2000 Zeichen lang sein."), string.Empty);
        }

        var successor = await _db.AuthoredElements.AsNoTracking()
            .Where(e => e.Id == successorElementId && e.ProjectId == projectId)
            .Select(e => new { e.Title, e.ElementType })
            .SingleOrDefaultAsync(ct);
        if (successor is null || !string.Equals(successor.ElementType, ElementTypes.ArchiMateApplicationComponent, StringComparison.Ordinal))
        {
            return (Bad("Als Nachfolger sind nur Applikationen (ArchiMate Application Component) desselben Workspaces zulässig."), string.Empty);
        }

        var edges = await _db.ApplicationSuccessions.AsNoTracking()
            .Where(s => s.ProjectId == projectId && (!excludeSuccessionId.HasValue || s.Id != excludeSuccessionId.Value))
            .Select(s => new { s.PredecessorElementId, s.SuccessorElementId })
            .ToListAsync(ct);

        if (edges.Any(e => e.PredecessorElementId == predecessorElementId && e.SuccessorElementId == successorElementId))
        {
            return (Bad($"«{successor.Title}» ist bereits als Nachfolger zugeordnet."), successor.Title);
        }

        if (HasSuccessionCycle(edges.Select(e => (e.PredecessorElementId, e.SuccessorElementId)), predecessorElementId, successorElementId))
        {
            return (Bad($"Die Zuordnung von «{successor.Title}» würde einen Zyklus in der Nachfolgekette erzeugen."), successor.Title);
        }

        return (null, successor.Title);
    }

    private static string SerializeSuccession(ApplicationSuccessionRecord record, string successorTitle) =>
        JsonSerializer.Serialize(new
        {
            successionId = record.Id,
            successorElementId = record.SuccessorElementId,
            successorTitle,
            scope = record.Scope
        }, SnapshotJsonOptions);

    private static string? NormalizeJustification(string? justification) =>
        string.IsNullOrWhiteSpace(justification) ? null : justification.Trim();
}
