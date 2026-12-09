using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services.Portfolio;

public sealed partial class PortfolioService
{
    private static readonly string[] ProcessVerbSuffixes =
    [
        " verarbeiten",
        " durchführen",
        " erstellen",
        " buchen",
        " versenden",
        " prüfen",
        " genehmigen",
        " erfassen",
        " ausführen"
    ];

    public async Task<PortfolioServiceResult<CapabilityPortfolioItemDto>> PatchCapabilityAssessmentAsync(
        Guid projectId,
        Guid elementId,
        Guid userId,
        string userDisplayName,
        PatchCapabilityPortfolioRequest request,
        ProjectAccessResult access,
        CancellationToken ct = default)
    {
        var element = await _db.ModelElements
            .Include(e => e.OwnerUser)
            .Include(e => e.LastReviewedByUser)
            .SingleOrDefaultAsync(e => e.Id == elementId && e.ProjectId == projectId, ct);

        if (element is null)
        {
            return PortfolioServiceResult<CapabilityPortfolioItemDto>.Fail(
                StatusCodes.Status404NotFound,
                "Capability wurde im Workspace nicht gefunden.");
        }

        if (!string.Equals(element.ElementType, ElementTypes.ArchiMateCapability, StringComparison.Ordinal))
        {
            return PortfolioServiceResult<CapabilityPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Capability-Bewertungen können nur für Elemente vom Typ ArchiMate Capability gepflegt werden.");
        }

        if (element.CatalogEntryId.HasValue)
        {
            return PortfolioServiceResult<CapabilityPortfolioItemDto>.Fail(
                StatusCodes.Status403Forbidden,
                "Katalogreferenzen werden zentral im Herausgeber-Workspace gepflegt.");
        }

        if (!await _accessService.CanEditEntityContentAsync(access, projectId, element.PackageId, element.OwnerUserId, ct))
        {
            return PortfolioServiceResult<CapabilityPortfolioItemDto>.Fail(
                StatusCodes.Status403Forbidden,
                "Keine Schreibberechtigung für das Abteilungs-Package dieser Capability.");
        }

        if (request.Justification is { Length: > 2000 })
        {
            return PortfolioServiceResult<CapabilityPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Die Begründung darf maximal 2000 Zeichen lang sein.");
        }

        string? nextDomainRole = null;
        if (request.DomainRoleSpecified)
        {
            nextDomainRole = string.IsNullOrWhiteSpace(request.DomainRole) ? null : request.DomainRole.Trim();
            if (nextDomainRole is not null && !CapabilityDomainRoles.IsValid(nextDomainRole))
            {
                return PortfolioServiceResult<CapabilityPortfolioItemDto>.Fail(
                    StatusCodes.Status400BadRequest,
                    $"Ungültige Domänengruppe '{nextDomainRole}'. Erlaubt: Strategic, Core, Supporting.");
            }
        }

        string? nextDifferentiation = null;
        if (request.DifferentiationSpecified)
        {
            nextDifferentiation = string.IsNullOrWhiteSpace(request.Differentiation) ? null : request.Differentiation.Trim();
            if (nextDifferentiation is not null && !CapabilityDifferentiations.IsValid(nextDifferentiation))
            {
                return PortfolioServiceResult<CapabilityPortfolioItemDto>.Fail(
                    StatusCodes.Status400BadRequest,
                    $"Ungültige Differenzierung '{nextDifferentiation}'. Erlaubt: Differentiating, Competitive, Commodity.");
            }
        }

        string? nextPaceLayer = null;
        if (request.PaceLayerSpecified)
        {
            nextPaceLayer = string.IsNullOrWhiteSpace(request.PaceLayer) ? null : request.PaceLayer.Trim();
            if (nextPaceLayer is not null && !CapabilityPaceLayers.IsValid(nextPaceLayer))
            {
                return PortfolioServiceResult<CapabilityPortfolioItemDto>.Fail(
                    StatusCodes.Status400BadRequest,
                    $"Ungültiger Pace Layer '{nextPaceLayer}'. Erlaubt: Innovation, Differentiation, SystemOfRecord.");
            }
        }

        string? nextSourcing = null;
        if (request.SourcingStrategySpecified)
        {
            nextSourcing = string.IsNullOrWhiteSpace(request.SourcingStrategy) ? null : request.SourcingStrategy.Trim();
            if (nextSourcing is not null && !CapabilitySourcingStrategies.IsValid(nextSourcing))
            {
                return PortfolioServiceResult<CapabilityPortfolioItemDto>.Fail(
                    StatusCodes.Status400BadRequest,
                    $"Ungültige Sourcing-Strategie '{nextSourcing}'. Erlaubt: Inhouse, StrategicPartner, BuySaaS, Outsource.");
            }
        }

        static string? ValidateScale(bool specified, int? value, string label)
        {
            if (!specified || !value.HasValue) return null;
            return value.Value is >= 1 and <= 5
                ? null
                : $"{label} muss zwischen 1 und 5 liegen.";
        }

        var scaleError =
            ValidateScale(request.StrategicImportanceSpecified, request.StrategicImportance, "Strategische Wichtigkeit")
            ?? ValidateScale(request.ProcessMaturitySpecified, request.ProcessMaturity, "Prozessreife (Ist)")
            ?? ValidateScale(request.TargetProcessMaturitySpecified, request.TargetProcessMaturity, "Prozessreife (Soll)")
            ?? ValidateScale(request.DataQualityMaturitySpecified, request.DataQualityMaturity, "Datenreife (Ist)")
            ?? ValidateScale(request.TargetDataQualityMaturitySpecified, request.TargetDataQualityMaturity, "Datenreife (Soll)")
            ?? ValidateScale(request.SkillsPeopleMaturitySpecified, request.SkillsPeopleMaturity, "Skills & Organisation (Ist)")
            ?? ValidateScale(request.TargetSkillsPeopleMaturitySpecified, request.TargetSkillsPeopleMaturity, "Skills & Organisation (Soll)")
            ?? ValidateScale(request.AutomationMaturitySpecified, request.AutomationMaturity, "Automatisierung (Ist)")
            ?? ValidateScale(request.TargetAutomationMaturitySpecified, request.TargetAutomationMaturity, "Automatisierung (Soll)")
            ?? ValidateScale(request.MeasurabilityMaturitySpecified, request.MeasurabilityMaturity, "Steuerung & Messbarkeit (Ist)")
            ?? ValidateScale(request.TargetMeasurabilityMaturitySpecified, request.TargetMeasurabilityMaturity, "Steuerung & Messbarkeit (Soll)")
            ?? ValidateScale(request.TechnologyMaturityOverrideSpecified, request.TechnologyMaturityOverride, "Technologie-Gesundheit (Manuell)")
            ?? ValidateScale(request.TargetTechnologyMaturitySpecified, request.TargetTechnologyMaturity, "Technologie-Gesundheit (Soll)");

        if (scaleError is not null)
        {
            return PortfolioServiceResult<CapabilityPortfolioItemDto>.Fail(StatusCodes.Status400BadRequest, scaleError);
        }

        Guid? resolvedOwnerUserId = element.OwnerUserId;
        var ownerChanged = false;
        if (request.OwnerUserIdSpecified)
        {
            resolvedOwnerUserId = request.OwnerUserId;
            ownerChanged = resolvedOwnerUserId != element.OwnerUserId;
            if (ownerChanged)
            {
                var pkgOwners = await _accessService.ResolveEffectivePackageOwnersAsync(projectId, ct);
                if (!access.CanAssignOwner(pkgOwners.GetValueOrDefault(element.PackageId)))
                {
                    return PortfolioServiceResult<CapabilityPortfolioItemDto>.Fail(
                        StatusCodes.Status403Forbidden,
                        "Den Owner dürfen nur Mitglieder der zuständigen Abteilung mit der Rolle Bearbeiten neu vergeben.");
                }

                if (resolvedOwnerUserId.HasValue)
                {
                    var assignable = await new Governance.OwnershipService(_db).GetAssignableOwnersAsync(projectId, ct);
                    if (assignable.All(m => m.UserId != resolvedOwnerUserId.Value))
                    {
                        return PortfolioServiceResult<CapabilityPortfolioItemDto>.Fail(
                            StatusCodes.Status400BadRequest,
                            "Als Owner können nur aktive Benutzer mit Zugriff auf diesen Workspace eingetragen werden.");
                    }
                }
            }
        }

        var (config, criteria) = await EnsureInitializedAsync(projectId, ct);
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var assessment = await _db.CapabilityAssessments
            .Include(a => a.LastAssessedByUser)
            .SingleOrDefaultAsync(a => a.ProjectId == projectId && a.ElementId == elementId, ct);

        if (assessment is null)
        {
            assessment = new CapabilityAssessment
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                ElementId = elementId,
                UpdatedAt = now
            };
            _db.CapabilityAssessments.Add(assessment);
        }

        var prevSnapshot = BuildCapabilitySnapshot(assessment, element.OwnerUserId);

        if (request.DomainRoleSpecified) assessment.DomainRole = nextDomainRole;
        if (request.DifferentiationSpecified) assessment.Differentiation = nextDifferentiation;
        if (request.PaceLayerSpecified) assessment.PaceLayer = nextPaceLayer;
        if (request.SourcingStrategySpecified) assessment.SourcingStrategy = nextSourcing;
        if (request.StrategicImportanceSpecified) assessment.StrategicImportance = request.StrategicImportance;
        if (request.ProcessMaturitySpecified) assessment.ProcessMaturity = request.ProcessMaturity;
        if (request.TargetProcessMaturitySpecified) assessment.TargetProcessMaturity = request.TargetProcessMaturity;
        if (request.DataQualityMaturitySpecified) assessment.DataQualityMaturity = request.DataQualityMaturity;
        if (request.TargetDataQualityMaturitySpecified) assessment.TargetDataQualityMaturity = request.TargetDataQualityMaturity;
        if (request.SkillsPeopleMaturitySpecified) assessment.SkillsPeopleMaturity = request.SkillsPeopleMaturity;
        if (request.TargetSkillsPeopleMaturitySpecified) assessment.TargetSkillsPeopleMaturity = request.TargetSkillsPeopleMaturity;
        if (request.AutomationMaturitySpecified) assessment.AutomationMaturity = request.AutomationMaturity;
        if (request.TargetAutomationMaturitySpecified) assessment.TargetAutomationMaturity = request.TargetAutomationMaturity;
        if (request.MeasurabilityMaturitySpecified) assessment.MeasurabilityMaturity = request.MeasurabilityMaturity;
        if (request.TargetMeasurabilityMaturitySpecified) assessment.TargetMeasurabilityMaturity = request.TargetMeasurabilityMaturity;
        if (request.TechnologyMaturityOverrideSpecified) assessment.TechnologyMaturityOverride = request.TechnologyMaturityOverride;
        if (request.TargetTechnologyMaturitySpecified) assessment.TargetTechnologyMaturity = request.TargetTechnologyMaturity;

        if (ownerChanged)
        {
            element.OwnerUserId = resolvedOwnerUserId;
            element.UpdatedAt = now;
        }

        assessment.LastAssessedAt = now;
        assessment.LastAssessedByUserId = userId;
        assessment.UpdatedAt = now;

        var newSnapshot = BuildCapabilitySnapshot(assessment, element.OwnerUserId);

        _db.PortfolioHistoryEntries.Add(new PortfolioHistoryEntry
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            ElementId = elementId,
            ElementTitleSnapshot = element.Title,
            ChangeType = PortfolioHistoryChangeTypes.CapabilityAssessmentUpdated,
            ChangedAt = now,
            ChangedByUserId = userId,
            ChangedByDisplayName = userDisplayName,
            Summary = "Capability-Bewertung aktualisiert",
            PreviousValueJson = JsonSerializer.Serialize(prevSnapshot, SnapshotJsonOptions),
            NewValueJson = JsonSerializer.Serialize(newSnapshot, SnapshotJsonOptions),
            Justification = string.IsNullOrWhiteSpace(request.Justification) ? null : request.Justification.Trim()
        });

        await _db.SaveChangesAsync(ct);

        if (ownerChanged)
        {
            var refreshedElement = await _db.ModelElements
                .AsNoTracking()
                .Include(e => e.Tags)
                .Include(e => e.LastReviewedByUser)
                .Include(e => e.OwnerUser)
                .SingleAsync(e => e.Id == elementId && e.ProjectId == projectId, ct);
            await _notifier.ElementUpdatedAsync(projectId, refreshedElement.ToDto(), ct);
        }

        var overview = await BuildOverviewAsync(projectId, config, criteria, access, ct, userDisplayName);
        var updatedCap = (overview.Capabilities ?? []).Single(c => c.ElementId == elementId);

        await _notifier.PortfolioCapabilityUpdatedAsync(
            projectId,
            new PortfolioCapabilityUpdatedEventDto(
                projectId,
                overview.Capabilities ?? [],
                overview.CapabilityCoverage ?? [],
                overview.Summary),
            ct);

        return PortfolioServiceResult<CapabilityPortfolioItemDto>.Ok(updatedCap);
    }

    public async Task<PortfolioServiceResult<CapabilityPortfolioItemDto>> SetCapabilityPlateauDecisionAsync(
        Guid projectId,
        Guid elementId,
        Guid plateauElementId,
        Guid userId,
        string userDisplayName,
        SetCapabilityPlateauDecisionRequest request,
        ProjectAccessResult access,
        CancellationToken ct = default)
    {
        var element = await _db.ModelElements
            .AsNoTracking()
            .SingleOrDefaultAsync(e => e.Id == elementId && e.ProjectId == projectId, ct);

        if (element is null)
        {
            return PortfolioServiceResult<CapabilityPortfolioItemDto>.Fail(
                StatusCodes.Status404NotFound,
                "Capability wurde im Workspace nicht gefunden.");
        }

        if (!string.Equals(element.ElementType, ElementTypes.ArchiMateCapability, StringComparison.Ordinal))
        {
            return PortfolioServiceResult<CapabilityPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Steuerungsentscheide können nur für Elemente vom Typ ArchiMate Capability gepflegt werden.");
        }

        if (!await _accessService.CanEditEntityContentAsync(access, projectId, element.PackageId, element.OwnerUserId, ct))
        {
            return PortfolioServiceResult<CapabilityPortfolioItemDto>.Fail(
                StatusCodes.Status403Forbidden,
                "Keine Schreibberechtigung für das Abteilungs-Package dieser Capability.");
        }

        var plateau = await _db.AuthoredElements
            .AsNoTracking()
            .SingleOrDefaultAsync(e => e.Id == plateauElementId && e.ProjectId == projectId, ct);

        if (plateau is null)
        {
            return PortfolioServiceResult<CapabilityPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Das gewählte Plateau wurde in diesem Workspace nicht gefunden.");
        }

        if (!string.Equals(plateau.ElementType, ElementTypes.ArchiMatePlateau, StringComparison.Ordinal))
        {
            return PortfolioServiceResult<CapabilityPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Steuerungsentscheide dürfen nur auf ein Element vom Typ ArchiMate Plateau verweisen.");
        }

        var normalizedDecision = string.IsNullOrWhiteSpace(request.Decision) ? null : request.Decision.Trim();
        if (normalizedDecision is not null && !CapabilityPlateauDecisions.IsValid(normalizedDecision))
        {
            return PortfolioServiceResult<CapabilityPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                $"Ungültiger Steuerungsentscheid '{normalizedDecision}'. Erlaubt: Start, Improve, Keep, Stop.");
        }

        var normalizedRationale = (request.Rationale ?? string.Empty).Trim();
        if (normalizedRationale.Length > 2000)
        {
            return PortfolioServiceResult<CapabilityPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Die Begründung des Steuerungsentscheids darf maximal 2000 Zeichen lang sein.");
        }

        if (request.Justification is { Length: > 2000 })
        {
            return PortfolioServiceResult<CapabilityPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Die Begründung darf maximal 2000 Zeichen lang sein.");
        }

        var (config, criteria) = await EnsureInitializedAsync(projectId, ct);
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var existing = await _db.CapabilityPlateauDecisions
            .SingleOrDefaultAsync(
                d => d.ProjectId == projectId && d.ElementId == elementId && d.PlateauElementId == plateauElementId,
                ct);

        var prevDecision = existing?.Decision;
        var prevRationale = existing?.Rationale ?? string.Empty;

        if (normalizedDecision is null)
        {
            if (existing is not null)
            {
                _db.CapabilityPlateauDecisions.Remove(existing);
            }
        }
        else if (existing is null)
        {
            _db.CapabilityPlateauDecisions.Add(new CapabilityPlateauDecision
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                ElementId = elementId,
                PlateauElementId = plateauElementId,
                Decision = normalizedDecision,
                Rationale = normalizedRationale,
                UpdatedAt = now,
                UpdatedByUserId = userId
            });
        }
        else
        {
            existing.Decision = normalizedDecision;
            existing.Rationale = normalizedRationale;
            existing.UpdatedAt = now;
            existing.UpdatedByUserId = userId;
        }

        if (prevDecision != normalizedDecision || prevRationale != normalizedRationale)
        {
            _db.PortfolioHistoryEntries.Add(new PortfolioHistoryEntry
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                ElementId = elementId,
                ElementTitleSnapshot = element.Title,
                ChangeType = PortfolioHistoryChangeTypes.CapabilityPlateauDecisionUpdated,
                ChangedAt = now,
                ChangedByUserId = userId,
                ChangedByDisplayName = userDisplayName,
                Summary = $"Steuerungsentscheid ({plateau.Title}): {FormatCapabilityDecisionLabel(prevDecision)} -> {FormatCapabilityDecisionLabel(normalizedDecision)}",
                PreviousValueJson = JsonSerializer.Serialize(new
                {
                    plateauElementId,
                    plateauTitle = plateau.Title,
                    decision = prevDecision,
                    rationale = prevRationale
                }, SnapshotJsonOptions),
                NewValueJson = JsonSerializer.Serialize(new
                {
                    plateauElementId,
                    plateauTitle = plateau.Title,
                    decision = normalizedDecision,
                    rationale = normalizedRationale
                }, SnapshotJsonOptions),
                Justification = string.IsNullOrWhiteSpace(request.Justification) ? null : request.Justification.Trim()
            });
        }

        await _db.SaveChangesAsync(ct);

        var overview = await BuildOverviewAsync(projectId, config, criteria, access, ct, userDisplayName);
        var updatedCap = (overview.Capabilities ?? []).Single(c => c.ElementId == elementId);

        await _notifier.PortfolioCapabilityUpdatedAsync(
            projectId,
            new PortfolioCapabilityUpdatedEventDto(
                projectId,
                overview.Capabilities ?? [],
                overview.CapabilityCoverage ?? [],
                overview.Summary),
            ct);

        return PortfolioServiceResult<CapabilityPortfolioItemDto>.Ok(updatedCap);
    }

    public static string FormatCapabilityDecisionLabel(string? decision) => decision switch
    {
        CapabilityPlateauDecisions.Start => "Start (Neu aufbauen)",
        CapabilityPlateauDecisions.Improve => "Improve (Investieren)",
        CapabilityPlateauDecisions.Keep => "Keep (Halten)",
        CapabilityPlateauDecisions.Stop => "Stop (Auslaufen lassen)",
        _ => "Nicht festgelegt"
    };

    private static object BuildCapabilitySnapshot(CapabilityAssessment a, Guid? ownerUserId) => new
    {
        domainRole = a.DomainRole,
        differentiation = a.Differentiation,
        paceLayer = a.PaceLayer,
        sourcingStrategy = a.SourcingStrategy,
        strategicImportance = a.StrategicImportance,
        processMaturity = a.ProcessMaturity,
        targetProcessMaturity = a.TargetProcessMaturity,
        dataQualityMaturity = a.DataQualityMaturity,
        targetDataQualityMaturity = a.TargetDataQualityMaturity,
        skillsPeopleMaturity = a.SkillsPeopleMaturity,
        targetSkillsPeopleMaturity = a.TargetSkillsPeopleMaturity,
        automationMaturity = a.AutomationMaturity,
        targetAutomationMaturity = a.TargetAutomationMaturity,
        measurabilityMaturity = a.MeasurabilityMaturity,
        targetMeasurabilityMaturity = a.TargetMeasurabilityMaturity,
        technologyMaturityOverride = a.TechnologyMaturityOverride,
        targetTechnologyMaturity = a.TargetTechnologyMaturity,
        ownerUserId
    };

    private static IReadOnlyList<CapabilityPortfolioItemDto> BuildCapabilityPortfolioItems(
        IReadOnlyList<ModelElement> projectElements,
        IReadOnlyList<ModelRelationship> allRelationships,
        IReadOnlyDictionary<Guid, ApplicationPortfolioItemDto> appItemsById,
        PortfolioConfig config,
        IReadOnlyDictionary<Guid, CapabilityAssessment> assessmentsByCapId,
        IReadOnlyDictionary<Guid, List<CapabilityPlateauDecision>> decisionsByCapId,
        StewardshipGraph graph,
        IReadOnlyDictionary<Guid, string> packagePaths,
        IReadOnlyDictionary<Guid, Guid?> packageOwners,
        ProjectAccessResult access,
        DateOnly today)
    {
        var capElements = projectElements
            .Where(e => string.Equals(e.ElementType, ElementTypes.ArchiMateCapability, StringComparison.Ordinal))
            .OrderBy(e => e.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.Id)
            .ToList();

        if (capElements.Count == 0)
        {
            return [];
        }

        var elementsById = projectElements.ToDictionary(e => e.Id);
        var capIds = capElements.Select(c => c.Id).ToHashSet();

        // 1. Build L1->L2->L3 hierarchy from Composition / Aggregation (fallback Specialization)
        var structuralParentByCapId = new Dictionary<Guid, Guid>();
        var specParentByCapId = new Dictionary<Guid, Guid>();

        foreach (var rel in allRelationships.OrderBy(r => r.Id))
        {
            if (!capIds.Contains(rel.SourceElementId!.Value) || !capIds.Contains(rel.TargetElementId!.Value)) continue;
            if (rel.SourceElementId!.Value == rel.TargetElementId!.Value) continue;

            if (rel.RelationshipType is RelationshipTypes.Composition or RelationshipTypes.Aggregation)
            {
                structuralParentByCapId.TryAdd(rel.TargetElementId!.Value, rel.SourceElementId!.Value);
            }
            else if (string.Equals(rel.RelationshipType, RelationshipTypes.Specialization, StringComparison.Ordinal))
            {
                specParentByCapId.TryAdd(rel.SourceElementId!.Value, rel.TargetElementId!.Value);
            }
        }

        var parentByCapId = new Dictionary<Guid, Guid>();
        foreach (var cap in capElements)
        {
            if (structuralParentByCapId.TryGetValue(cap.Id, out var p))
            {
                parentByCapId[cap.Id] = p;
            }
            else if (specParentByCapId.TryGetValue(cap.Id, out var sp))
            {
                parentByCapId[cap.Id] = sp;
            }
        }

        // Break any cycles deterministically
        foreach (var cap in capElements)
        {
            if (!parentByCapId.TryGetValue(cap.Id, out var parentId)) continue;
            var seen = new HashSet<Guid> { cap.Id };
            var cur = parentId;
            while (true)
            {
                if (!seen.Add(cur))
                {
                    parentByCapId.Remove(cap.Id);
                    break;
                }
                if (!parentByCapId.TryGetValue(cur, out var next)) break;
                cur = next;
            }
        }

        var childrenByCapId = capElements.ToDictionary(c => c.Id, _ => new List<Guid>());
        foreach (var (childId, parentId) in parentByCapId)
        {
            if (childrenByCapId.TryGetValue(parentId, out var list))
            {
                list.Add(childId);
            }
        }

        var levelByCapId = new Dictionary<Guid, int>();
        var effectiveDomainRoleByCapId = new Dictionary<Guid, string?>();

        void AssignTopDown(Guid capId, int level, string? inheritedRole)
        {
            levelByCapId[capId] = level;
            var el = elementsById[capId];
            var ownRole = el.CatalogEntryId.HasValue
                ? el.CatalogCapabilityDomainRole
                : assessmentsByCapId.GetValueOrDefault(capId)?.DomainRole;
            var effectiveRole = !string.IsNullOrWhiteSpace(ownRole) ? ownRole : inheritedRole;
            effectiveDomainRoleByCapId[capId] = effectiveRole;

            foreach (var childId in childrenByCapId[capId])
            {
                AssignTopDown(childId, level + 1, effectiveRole);
            }
        }

        foreach (var cap in capElements.Where(c => !parentByCapId.ContainsKey(c.Id)))
        {
            AssignTopDown(cap.Id, 1, null);
        }

        // Fallback if any node wasn't visited
        foreach (var cap in capElements)
        {
            if (!levelByCapId.ContainsKey(cap.Id))
            {
                AssignTopDown(cap.Id, 1, null);
            }
        }

        // 2. Build adjacency for 1-2 hop lineage lookup (ignoring Capability<->Capability composition edges)
        var neighborsByElementId = new Dictionary<Guid, List<(Guid OtherId, string RelType, bool Outgoing)>>();
        foreach (var rel in allRelationships)
        {
            if (!elementsById.ContainsKey(rel.SourceElementId!.Value) || !elementsById.ContainsKey(rel.TargetElementId!.Value)) continue;
            if (!neighborsByElementId.TryGetValue(rel.SourceElementId!.Value, out var srcList))
            {
                srcList = new List<(Guid, string, bool)>();
                neighborsByElementId[rel.SourceElementId!.Value] = srcList;
            }
            srcList.Add((rel.TargetElementId!.Value, rel.RelationshipType, true));

            if (rel.SourceElementId!.Value != rel.TargetElementId!.Value)
            {
                if (!neighborsByElementId.TryGetValue(rel.TargetElementId!.Value, out var tgtList))
                {
                    tgtList = new List<(Guid, string, bool)>();
                    neighborsByElementId[rel.TargetElementId!.Value] = tgtList;
                }
                tgtList.Add((rel.SourceElementId!.Value, rel.RelationshipType, false));
            }
        }

        LinkedModelElementRefDto ToRef(ModelElement e) =>
            new(e.Id, e.Title, e.ElementType, packagePaths.GetValueOrDefault(e.PackageId, string.Empty));

        IReadOnlyList<LinkedModelElementRefDto> CollectConnected(Guid startId, Func<string, bool> targetPredicate, int maxHops = 2)
        {
            var found = new Dictionary<Guid, LinkedModelElementRefDto>();
            var visited = new HashSet<Guid> { startId };
            var queue = new Queue<(Guid Id, int Depth)>();
            queue.Enqueue((startId, 0));

            while (queue.Count > 0)
            {
                var (cur, depth) = queue.Dequeue();
                if (depth >= maxHops || !neighborsByElementId.TryGetValue(cur, out var adj)) continue;

                foreach (var (otherId, relType, _) in adj)
                {
                    if (!elementsById.TryGetValue(otherId, out var other)) continue;
                    // Do not cross into sibling/parent/child capabilities during lineage lookup
                    if (other.ElementType == ElementTypes.ArchiMateCapability) continue;

                    if (targetPredicate(other.ElementType))
                    {
                        found.TryAdd(other.Id, ToRef(other));
                    }

                    // Traverse through intermediate behavioral/strategy/business/application services & processes
                    if (depth + 1 < maxHops && visited.Add(other.Id) &&
                        other.ElementType is
                            ElementTypes.ArchiMateBusinessProcess or
                            ElementTypes.ArchiMateBusinessFunction or
                            ElementTypes.ArchiMateBusinessInteraction or
                            ElementTypes.ArchiMateBusinessService or
                            ElementTypes.ArchiMateApplicationService or
                            ElementTypes.ArchiMateApplicationComponent or
                            ElementTypes.ArchiMateCourseOfAction or
                            ElementTypes.ArchiMateValueStream)
                    {
                        // Avoid hopping across pure horizontal Associations at depth >= 1
                        if (depth == 0 || relType != RelationshipTypes.Association)
                        {
                            queue.Enqueue((other.Id, depth + 1));
                        }
                    }
                }
            }

            return found.Values.OrderBy(r => r.Title, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // Precompute system/software tokens for "What, never how" guardrail
        var systemTokens = projectElements
            .Where(e => e.ElementType is ElementTypes.ArchiMateApplicationComponent or ElementTypes.ArchiMateSystemSoftware)
            .SelectMany(e => new[] { e.Title, e.Alias })
            .Select(s => (s ?? string.Empty).Trim())
            .Where(s => s.Length >= 3)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        static (bool Warn, string? Hint) CheckNaming(string title, IReadOnlyList<string> tokens)
        {
            var trimmed = (title ?? string.Empty).Trim();
            if (trimmed.Length == 0) return (false, null);

            foreach (var token in tokens)
            {
                if (Regex.IsMatch(trimmed, $@"\b{Regex.Escape(token!)}\b", RegexOptions.IgnoreCase))
                {
                    return (true, $"Enthält System-/Techniknamen „{token}“ – Capabilities sollten technologieneutral das fachliche „Was“ beschreiben.");
                }
            }

            foreach (var suffix in ProcessVerbSuffixes)
            {
                if (trimmed.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                {
                    return (true, "Titel klingt nach Aktivität/Prozess – Capabilities sollten als Substantive formuliert werden (z. B. „Rechnungsstellung“ statt „Rechnung erstellen“).");
                }
            }

            return (false, null);
        }

        CapabilityLineageAppRefDto ToAppRef(ApplicationPortfolioItemDto app)
        {
            var hasTechRisk = (app.EndOfLifeDate.HasValue && app.EndOfLifeDate.Value < today &&
                               app.LifecycleStatus != PortfolioLifecycleStatuses.Retired) ||
                              (app.Technologies ?? []).Any(t =>
                                  (t.VendorSupportEndDate.HasValue && t.VendorSupportEndDate.Value < today) ||
                                  t.TechnologyStandardStatus == TechnologyStandardStatuses.Retired);

            return new CapabilityLineageAppRefDto(
                ElementId: app.ElementId,
                Title: app.Title,
                PackagePath: app.PackagePath,
                EffectiveRecommendation: app.EffectiveRecommendation,
                LifecycleStatus: app.LifecycleStatus,
                ActivePlateauTargetStatus: app.ActivePlateauTargetStatus,
                TotalAnnualCost: app.TotalAnnualCost,
                HasEolOrTechRisk: hasTechRisk,
                PlateauStatuses: app.PlateauStatuses ?? [],
                OrganizationalUnit: string.IsNullOrWhiteSpace(app.OrganizationalUnit) ? null : app.OrganizationalUnit);
        }

        // Collect subtree capability IDs
        HashSet<Guid> GetSubtreeIds(Guid rootCapId)
        {
            var set = new HashSet<Guid> { rootCapId };
            var q = new Queue<Guid>();
            q.Enqueue(rootCapId);
            while (q.Count > 0)
            {
                var cur = q.Dequeue();
                foreach (var childId in childrenByCapId[cur])
                {
                    if (set.Add(childId)) q.Enqueue(childId);
                }
            }
            return set;
        }

        var result = new List<CapabilityPortfolioItemDto>(capElements.Count);
        foreach (var cap in capElements)
        {
            var isCatalogRef = cap.CatalogEntryId.HasValue;
            assessmentsByCapId.TryGetValue(cap.Id, out var assessment);

            var level = levelByCapId[cap.Id];
            Guid? parentId = parentByCapId.TryGetValue(cap.Id, out var pid) ? pid : null;
            var parentTitle = parentId.HasValue && elementsById.TryGetValue(parentId.Value, out var pel) ? pel.Title : null;
            var childIds = childrenByCapId[cap.Id];

            var domainRole = isCatalogRef ? cap.CatalogCapabilityDomainRole : assessment?.DomainRole;
            var effectiveDomainRole = effectiveDomainRoleByCapId[cap.Id];
            var differentiation = isCatalogRef ? cap.CatalogCapabilityDifferentiation : assessment?.Differentiation;
            var strategicImportance = isCatalogRef ? cap.CatalogCapabilityStrategicImportance : assessment?.StrategicImportance;

            var directAppRefs = (graph.ApplicationsByCapabilityId.GetValueOrDefault(cap.Id) ?? [])
                .Select(r => appItemsById.GetValueOrDefault(r.ElementId))
                .Where(a => a is not null)
                .Select(a => ToAppRef(a!))
                .OrderBy(a => a.Title, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var subtreeIds = GetSubtreeIds(cap.Id);
            var rollupAppMap = new Dictionary<Guid, ApplicationPortfolioItemDto>();
            foreach (var subCapId in subtreeIds)
            {
                foreach (var appRef in graph.ApplicationsByCapabilityId.GetValueOrDefault(subCapId) ?? [])
                {
                    if (appItemsById.TryGetValue(appRef.ElementId, out var appItem))
                    {
                        rollupAppMap.TryAdd(appItem.ElementId, appItem);
                    }
                }
            }

            var rollupAppsOrdered = rollupAppMap.Values
                .OrderBy(a => a.Title, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var rollupAppRefs = rollupAppsOrdered.Select(ToAppRef).ToList();

            var activeApps = rollupAppsOrdered
                .Where(a => !string.Equals(a.LifecycleStatus, PortfolioLifecycleStatuses.Retired, StringComparison.OrdinalIgnoreCase))
                .ToList();

            var activeAppCount = activeApps.Count;
            var coverageStatus = activeAppCount switch
            {
                0 => "WhiteSpot",
                1 => "Covered",
                2 => "Overlap",
                _ => "Redundant"
            };

            decimal? rollupAnnualCost = activeApps.Any(a => a.TotalAnnualCost.HasValue)
                ? activeApps.Where(a => a.TotalAnnualCost.HasValue).Sum(a => a.TotalAnnualCost!.Value)
                : null;

            var riskAppCount = rollupAppRefs.Count(a =>
                !string.Equals(a.LifecycleStatus, PortfolioLifecycleStatuses.Retired, StringComparison.OrdinalIgnoreCase) &&
                a.HasEolOrTechRisk);

            // Derived Technology Health (1.0 - 5.0)
            decimal? derivedTechHealth = null;
            var healthFactors = new List<CapabilityTechHealthFactorDto>();
            if (activeApps.Count > 0)
            {
                var ratedTechScores = activeApps.Where(a => a.TechnicalScore.HasValue).Select(a => a.TechnicalScore!.Value).ToList();
                var baseScore = ratedTechScores.Count > 0 ? ratedTechScores.Average() : 3.5m;
                var penalty = 0m;

                foreach (var app in activeApps)
                {
                    if (app.TechnicalScore.HasValue && app.TechnicalScore.Value < 2.5m)
                    {
                        healthFactors.Add(new CapabilityTechHealthFactorDto(
                            app.ElementId,
                            app.Title,
                            ElementTypes.ArchiMateApplicationComponent,
                            $"Niedrige technische Eignung ({app.TechnicalScore.Value.ToString("0.0", CultureInfo.GetCultureInfo("de-CH"))})"));
                    }

                    if (app.EndOfLifeDate.HasValue && app.EndOfLifeDate.Value < today)
                    {
                        penalty += 0.8m;
                        healthFactors.Add(new CapabilityTechHealthFactorDto(
                            app.ElementId,
                            app.Title,
                            ElementTypes.ArchiMateApplicationComponent,
                            $"EoL überschritten ({app.EndOfLifeDate.Value:yyyy-MM-dd})"));
                    }

                    foreach (var tech in app.Technologies ?? [])
                    {
                        if (tech.VendorSupportEndDate.HasValue && tech.VendorSupportEndDate.Value < today)
                        {
                            penalty += 0.6m;
                            healthFactors.Add(new CapabilityTechHealthFactorDto(
                                tech.ElementId,
                                tech.Title,
                                tech.ElementType,
                                $"Support abgelaufen ({tech.VendorSupportEndDate.Value:yyyy-MM-dd})"));
                        }
                        else if (tech.TechnologyStandardStatus == TechnologyStandardStatuses.Retired)
                        {
                            penalty += 0.6m;
                            healthFactors.Add(new CapabilityTechHealthFactorDto(
                                tech.ElementId,
                                tech.Title,
                                tech.ElementType,
                                "Technologie ausgemustert"));
                        }
                        else if (tech.TechnologyStandardStatus == TechnologyStandardStatuses.Restricted ||
                                 (tech.VendorSupportEndDate.HasValue && tech.VendorSupportEndDate.Value <= today.AddDays(180)))
                        {
                            penalty += 0.3m;
                            healthFactors.Add(new CapabilityTechHealthFactorDto(
                                tech.ElementId,
                                tech.Title,
                                tech.ElementType,
                                "Support oder Standardstatus eingeschränkt"));
                        }
                    }
                }

                penalty = Math.Min(penalty, 2.0m);
                derivedTechHealth = Math.Round(Math.Clamp(baseScore - penalty, 1.0m, 5.0m), 1, MidpointRounding.AwayFromZero);
            }

            var techOverride = isCatalogRef ? null : assessment?.TechnologyMaturityOverride;
            var effectiveTechMaturity = techOverride.HasValue ? (decimal?)techOverride.Value : derivedTechHealth;

            var currentDims = new List<decimal>();
            if (!isCatalogRef && assessment is not null)
            {
                if (assessment.ProcessMaturity.HasValue) currentDims.Add(assessment.ProcessMaturity.Value);
                if (assessment.DataQualityMaturity.HasValue) currentDims.Add(assessment.DataQualityMaturity.Value);
                if (assessment.SkillsPeopleMaturity.HasValue) currentDims.Add(assessment.SkillsPeopleMaturity.Value);
                if (assessment.AutomationMaturity.HasValue) currentDims.Add(assessment.AutomationMaturity.Value);
                if (assessment.MeasurabilityMaturity.HasValue) currentDims.Add(assessment.MeasurabilityMaturity.Value);
            }
            if (effectiveTechMaturity.HasValue) currentDims.Add(effectiveTechMaturity.Value);
            decimal? currentMaturity = currentDims.Count > 0 ? Math.Round(currentDims.Average(), 2) : null;

            var targetDims = new List<decimal>();
            if (!isCatalogRef && assessment is not null)
            {
                if (assessment.TargetProcessMaturity.HasValue) targetDims.Add(assessment.TargetProcessMaturity.Value);
                if (assessment.TargetDataQualityMaturity.HasValue) targetDims.Add(assessment.TargetDataQualityMaturity.Value);
                if (assessment.TargetSkillsPeopleMaturity.HasValue) targetDims.Add(assessment.TargetSkillsPeopleMaturity.Value);
                if (assessment.TargetAutomationMaturity.HasValue) targetDims.Add(assessment.TargetAutomationMaturity.Value);
                if (assessment.TargetMeasurabilityMaturity.HasValue) targetDims.Add(assessment.TargetMeasurabilityMaturity.Value);
                if (assessment.TargetTechnologyMaturity.HasValue) targetDims.Add(assessment.TargetTechnologyMaturity.Value);
            }
            decimal? targetMaturity = targetDims.Count > 0 ? Math.Round(targetDims.Average(), 2) : null;
            decimal? maturityGap = currentMaturity.HasValue && targetMaturity.HasValue
                ? Math.Round(targetMaturity.Value - currentMaturity.Value, 2)
                : null;
            decimal? strategicGap = currentMaturity.HasValue && strategicImportance.HasValue
                ? Math.Round(strategicImportance.Value - currentMaturity.Value, 2)
                : null;

            // Lineage collections
            var goals = CollectConnected(cap.Id, t => t is ElementTypes.ArchiMateGoal or ElementTypes.ArchiMateOutcome);
            var valueStreams = CollectConnected(cap.Id, t => t == ElementTypes.ArchiMateValueStream);
            var coursesOfAction = CollectConnected(cap.Id, t => t == ElementTypes.ArchiMateCourseOfAction);
            var businessProcesses = CollectConnected(cap.Id, t => t is ElementTypes.ArchiMateBusinessProcess or ElementTypes.ArchiMateBusinessFunction or ElementTypes.ArchiMateBusinessInteraction);
            var appServices = CollectConnected(cap.Id, t => t == ElementTypes.ArchiMateApplicationService);
            var dataObjects = CollectConnected(cap.Id, t => t is ElementTypes.ArchiMateDataObject or ElementTypes.ArchiMateBusinessObject, maxHops: 3);
            var resourcesAndActors = CollectConnected(cap.Id, t => t is ElementTypes.ArchiMateResource or ElementTypes.ArchiMateBusinessActor or ElementTypes.ArchiMateBusinessRole);
            var workPackagesAndGaps = CollectConnected(cap.Id, t => t is ElementTypes.ArchiMateWorkPackage or ElementTypes.ArchiMateGap);

            var plateauDecisions = (decisionsByCapId.GetValueOrDefault(cap.Id) ?? [])
                .OrderBy(d => d.PlateauElement?.Title ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .Select(d => new CapabilityPlateauDecisionDto(
                    d.PlateauElementId,
                    d.PlateauElement?.Title ?? string.Empty,
                    d.Decision,
                    d.Rationale,
                    d.UpdatedAt,
                    d.UpdatedByUser?.DisplayName))
                .ToList();

            var activePlateauDecision = config.ActivePlateauElementId.HasValue
                ? plateauDecisions.FirstOrDefault(d => d.PlateauElementId == config.ActivePlateauElementId.Value)?.Decision
                : null;

            var (hasHowWarning, howHint) = CheckNaming(cap.Title, systemTokens);
            var canEdit = !isCatalogRef && access.CanEditEntityContent(packageOwners.GetValueOrDefault(cap.PackageId), cap.OwnerUserId);

            var missingFields = ComputeCapabilityMissingFields(
                cap,
                assessment,
                level,
                effectiveDomainRole,
                strategicImportance,
                childIds.Count,
                activeAppCount,
                businessProcesses.Count,
                isCatalogRef);

            result.Add(new CapabilityPortfolioItemDto(
                ElementId: cap.Id,
                PackageId: cap.PackageId,
                PackagePath: packagePaths.GetValueOrDefault(cap.PackageId, string.Empty),
                Title: cap.Title,
                Alias: cap.Alias,
                Description: cap.Description,
                IsCatalogReference: isCatalogRef,
                CatalogPublisher: cap.CatalogPublisher,
                Level: level,
                ParentCapabilityId: parentId,
                ParentCapabilityTitle: parentTitle,
                ChildCapabilityIds: childIds,
                DomainRole: domainRole,
                EffectiveDomainRole: effectiveDomainRole,
                Differentiation: differentiation,
                PaceLayer: isCatalogRef ? null : assessment?.PaceLayer,
                SourcingStrategy: isCatalogRef ? null : assessment?.SourcingStrategy,
                StrategicImportance: strategicImportance,
                ProcessMaturity: isCatalogRef ? null : assessment?.ProcessMaturity,
                TargetProcessMaturity: isCatalogRef ? null : assessment?.TargetProcessMaturity,
                DataQualityMaturity: isCatalogRef ? null : assessment?.DataQualityMaturity,
                TargetDataQualityMaturity: isCatalogRef ? null : assessment?.TargetDataQualityMaturity,
                SkillsPeopleMaturity: isCatalogRef ? null : assessment?.SkillsPeopleMaturity,
                TargetSkillsPeopleMaturity: isCatalogRef ? null : assessment?.TargetSkillsPeopleMaturity,
                AutomationMaturity: isCatalogRef ? null : assessment?.AutomationMaturity,
                TargetAutomationMaturity: isCatalogRef ? null : assessment?.TargetAutomationMaturity,
                MeasurabilityMaturity: isCatalogRef ? null : assessment?.MeasurabilityMaturity,
                TargetMeasurabilityMaturity: isCatalogRef ? null : assessment?.TargetMeasurabilityMaturity,
                DerivedTechnologyHealth: derivedTechHealth,
                TechnologyMaturityOverride: techOverride,
                EffectiveTechnologyMaturity: effectiveTechMaturity,
                TargetTechnologyMaturity: isCatalogRef ? null : assessment?.TargetTechnologyMaturity,
                TechnologyHealthFactors: healthFactors
                    .GroupBy(f => (f.ElementId, f.Reason))
                    .Select(g => g.First())
                    .ToList(),
                CurrentMaturity: currentMaturity,
                TargetMaturity: targetMaturity,
                MaturityGap: maturityGap,
                StrategicGap: strategicGap,
                DirectApplications: directAppRefs,
                RollupApplications: rollupAppRefs,
                ActiveApplicationCount: activeAppCount,
                CoverageStatus: coverageStatus,
                RollupAnnualCost: rollupAnnualCost,
                RiskApplicationCount: riskAppCount,
                GoalsAndOutcomes: goals,
                ValueStreams: valueStreams,
                CoursesOfAction: coursesOfAction,
                BusinessProcesses: businessProcesses,
                ApplicationServices: appServices,
                DataObjects: dataObjects,
                ResourcesAndActors: resourcesAndActors,
                WorkPackagesAndGaps: workPackagesAndGaps,
                ActivePlateauDecision: activePlateauDecision,
                PlateauDecisions: plateauDecisions,
                OwnerUserId: cap.OwnerUserId,
                OwnerDisplayName: isCatalogRef ? cap.CatalogOwner : (cap.OwnerUserId.HasValue ? cap.OwnerUser?.DisplayName : null),
                LastReviewedAt: cap.LastReviewedAt,
                LastReviewedByDisplayName: cap.LastReviewedByUser?.DisplayName,
                LastAssessedAt: isCatalogRef ? null : assessment?.LastAssessedAt,
                LastAssessedByDisplayName: isCatalogRef ? null : assessment?.LastAssessedByUser?.DisplayName,
                UpdatedAt: assessment?.UpdatedAt ?? cap.UpdatedAt,
                CanEdit: canEdit,
                MissingFields: missingFields,
                HasHowNamingWarning: hasHowWarning,
                HowNamingHint: howHint));
        }

        return result;
    }

    private static IReadOnlyList<string> ComputeCapabilityMissingFields(
        ModelElement cap,
        CapabilityAssessment? assessment,
        int level,
        string? effectiveDomainRole,
        int? strategicImportance,
        int childCount,
        int activeAppCount,
        int businessProcessCount,
        bool isCatalogRef)
    {
        var missing = new List<string>();
        if (!isCatalogRef)
        {
            if (!cap.OwnerUserId.HasValue) missing.Add("Owner");
            if (string.IsNullOrWhiteSpace(cap.Description)) missing.Add("Description");
            if (!cap.LastReviewedAt.HasValue) missing.Add("ModelReview");
            if (level == 1 && string.IsNullOrWhiteSpace(effectiveDomainRole)) missing.Add("DomainRole");
            if (level <= 2 && !strategicImportance.HasValue) missing.Add("StrategicImportance");
            if (level <= 2 && !HasAnyAuthoredMaturity(assessment)) missing.Add("Maturity");
        }

        if (childCount == 0 && activeAppCount == 0 && businessProcessCount == 0)
        {
            missing.Add("Uncovered");
        }

        return missing;
    }

    private static bool HasAnyAuthoredMaturity(CapabilityAssessment? a) =>
        a is not null &&
        (a.ProcessMaturity.HasValue ||
         a.DataQualityMaturity.HasValue ||
         a.SkillsPeopleMaturity.HasValue ||
         a.AutomationMaturity.HasValue ||
         a.MeasurabilityMaturity.HasValue ||
         a.TechnologyMaturityOverride.HasValue);
}
