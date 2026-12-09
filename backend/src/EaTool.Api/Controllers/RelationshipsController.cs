using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Filters;
using EaTool.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Controllers;

[ApiController]
[Authorize]
[RequireProjectAccess(ProjectAccessLevel.Edit)]
[Route("api/projects/{projectId:guid}/relationships")]
public sealed class RelationshipsController : ControllerBase
{
    private readonly EaToolDbContext _db;
    private readonly CollaborationNotifier _notifier;
    private readonly ProjectAccessService _accessService;

    public RelationshipsController(
        EaToolDbContext db,
        CollaborationNotifier notifier,
        ProjectAccessService accessService)
    {
        _db = db;
        _notifier = notifier;
        _accessService = accessService;
    }

    [HttpPost]
    public async Task<ActionResult<CreateRelationshipResponse>> CreateRelationship(
        Guid projectId,
        [FromBody] CreateRelationshipRequest request,
        CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;

        if (!RelationshipTypes.IsValid(request.RelationshipType))
        {
            return BadRequest(new { message = $"Invalid relationshipType '{request.RelationshipType}'. Allowed values: {string.Join(", ", RelationshipTypes.Allowed)}." });
        }

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        if (request.SourceRelationshipId.HasValue || request.TargetRelationshipId.HasValue)
            await RelationshipRuleService.LockWorkspaceAsync(_db, projectId, ct);

        var source = await RelationshipEndpointResolver.ResolveAsync(
            _db, projectId, request.SourceElementId, request.SourceRelationshipId, ct);
        var target = await RelationshipEndpointResolver.ResolveAsync(
            _db, projectId, request.TargetElementId, request.TargetRelationshipId, ct);
        if (source is null || target is null)
            return BadRequest(new { message = "Gib für Quelle und Ziel je ein vorhandenes Element oder eine vorhandene Beziehung aus diesem Workspace an." });

        var owners = await _accessService.ResolveEffectivePackageOwnersAsync(projectId, ct);
        var canEditEndpoints = source.CanAuthor(access, owners) || target.CanAuthor(access, owners);
        if (!canEditEndpoints)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Beziehungen dürfen nur angelegt werden, wenn du mindestens eines der beiden Elemente bzw. dessen Abteilung pflegen darfst."
            });
        }

        var normalizedAccessType = string.IsNullOrWhiteSpace(request.AccessType) ? null : request.AccessType.Trim();
        var normalizedInfluenceModifier = string.IsNullOrWhiteSpace(request.InfluenceModifier) ? null : request.InfluenceModifier.Trim();
        var normalizedIsDirected = request.IsDirected;
        var normalizedSourceMultiplicity = string.IsNullOrWhiteSpace(request.SourceMultiplicity) ? null : request.SourceMultiplicity.Trim();
        var normalizedTargetMultiplicity = string.IsNullOrWhiteSpace(request.TargetMultiplicity) ? null : request.TargetMultiplicity.Trim();
        var normalizedSourceRole = string.IsNullOrWhiteSpace(request.SourceRole) ? null : request.SourceRole.Trim();
        var normalizedTargetRole = string.IsNullOrWhiteSpace(request.TargetRole) ? null : request.TargetRole.Trim();
        var normalizedStereotype = string.IsNullOrWhiteSpace(request.Stereotype) ? null : request.Stereotype.Trim();
        var normalizedIsDefaultFlow = request.IsDefaultFlow;
        var normalizedConditionExpression = string.IsNullOrWhiteSpace(request.ConditionExpression) ? null : request.ConditionExpression.Trim();
        var normalizedCrudFlags = string.IsNullOrWhiteSpace(request.CrudFlags) ? null : CrudFlags.Normalize(request.CrudFlags);
        if (!string.IsNullOrWhiteSpace(request.CrudFlags) && normalizedCrudFlags is null)
        {
            return BadRequest(new { message = $"Invalid crudFlags '{request.CrudFlags}'. Allowed: any subset of the letters C, R, U, D." });
        }
        if (normalizedCrudFlags is { Length: 0 }) normalizedCrudFlags = null;
        var normalizedIsSystemOfRecord = request.IsSystemOfRecord ?? false;

        var exchangedObjectIds = DeduplicatePreserveOrder(request.ExchangedObjectIds);
        if (exchangedObjectIds.Count > 0)
        {
            if (!string.Equals(request.RelationshipType, RelationshipTypes.Flow, StringComparison.Ordinal))
            {
                return BadRequest(new { message = "exchangedObjectIds sind nur für Flow-Beziehungen zulässig." });
            }

            var exchangedError = await ValidateExchangedObjectIdsAsync(projectId, exchangedObjectIds, ct);
            if (exchangedError is not null)
            {
                return BadRequest(new { message = exchangedError });
            }
        }

        if (!ArchiMateRelationshipEndpointRules.ValidateRelationship(
                source.Type,
                target.Type,
                request.RelationshipType,
                normalizedAccessType,
                normalizedInfluenceModifier,
                normalizedIsDirected,
                out var relValidationError,
                out var allowedTypes,
                normalizedSourceMultiplicity,
                normalizedTargetMultiplicity,
                normalizedSourceRole,
                normalizedTargetRole,
                normalizedStereotype,
                normalizedIsDefaultFlow,
                normalizedConditionExpression,
                normalizedCrudFlags,
                normalizedIsSystemOfRecord))
        {
            return BadRequest(new
            {
                message = relValidationError,
                allowedRelationshipTypes = allowedTypes
            });
        }

        var hasSourceViewEndpoint = request.SourceNodeId.HasValue || request.SourceEdgeId.HasValue;
        var hasTargetViewEndpoint = request.TargetNodeId.HasValue || request.TargetEdgeId.HasValue;
        var hasAnyViewEdgeField = request.ViewId.HasValue || hasSourceViewEndpoint || hasTargetViewEndpoint;
        var hasAllViewEdgeFields = request.ViewId.HasValue && hasSourceViewEndpoint && hasTargetViewEndpoint;
        if (hasAnyViewEdgeField && !hasAllViewEdgeFields)
        {
            return BadRequest(new { message = "Gib für eine Kante die View sowie für Quelle und Ziel je einen Knoten oder eine Kante an." });
        }

        if (hasAllViewEdgeFields)
        {
            if (!EdgeHandles.IsValidOrNull(request.SourceHandle) || (request.SourceEdgeId.HasValue && request.SourceHandle is not null))
            {
                return BadRequest(new { message = $"Invalid sourceHandle '{request.SourceHandle}'. Allowed values: {string.Join(", ", EdgeHandles.Allowed)}." });
            }

            if (!EdgeHandles.IsValidOrNull(request.TargetHandle) || (request.TargetEdgeId.HasValue && request.TargetHandle is not null))
            {
                return BadRequest(new { message = $"Invalid targetHandle '{request.TargetHandle}'. Allowed values: {string.Join(", ", EdgeHandles.Allowed)}." });
            }

            if (!DtoMapper.AreWaypointsValid(request.Waypoints, out var waypointError))
            {
                return BadRequest(new { message = waypointError });
            }

            var viewId = request.ViewId!.Value;
            var viewInfo = await _db.DiagramViews
                .AsNoTracking()
                .Where(v => v.Id == viewId && v.ProjectId == projectId)
                .Select(v => new { v.Id, v.PackageId, v.IsLocked, v.OwnerUserId })
                .SingleOrDefaultAsync(ct);
            if (viewInfo is null)
            {
                return BadRequest(new { message = "View not found in this project." });
            }

            if (!access.CanEditEntityContent(owners.GetValueOrDefault(viewInfo.PackageId), viewInfo.OwnerUserId))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    message = "Keine Schreibberechtigung für die Ziel-View."
                });
            }

            if (viewInfo.IsLocked)
            {
                return Conflict(new
                {
                    message = "Die View ist schreibgeschützt. Bitte hebe zuerst den Schreibschutz auf."
                });
            }

            if (!await RelationshipEndpointResolver.MatchesViewEndpointAsync(
                    _db, viewId, request.SourceNodeId, request.SourceEdgeId, request.SourceElementId, request.SourceRelationshipId, ct) ||
                !await RelationshipEndpointResolver.MatchesViewEndpointAsync(
                    _db, viewId, request.TargetNodeId, request.TargetEdgeId, request.TargetElementId, request.TargetRelationshipId, ct))
            {
                return BadRequest(new { message = "Die Kantenendpunkte müssen in derselben View liegen und den Endpunkten der Beziehung entsprechen." });
            }
        }

        var relationshipId = Guid.NewGuid();
        var relationship = new ModelRelationship
        {
            Id = relationshipId,
            ProjectId = projectId,
            SourceElementId = request.SourceElementId,
            TargetElementId = request.TargetElementId,
            SourceRelationshipId = request.SourceRelationshipId,
            TargetRelationshipId = request.TargetRelationshipId,
            RelationshipType = request.RelationshipType,
            Name = request.Name ?? string.Empty,
            Description = request.Description ?? string.Empty,
            AccessType = normalizedAccessType,
            InfluenceModifier = normalizedInfluenceModifier,
            IsDirected = normalizedIsDirected,
            SourceMultiplicity = normalizedSourceMultiplicity,
            TargetMultiplicity = normalizedTargetMultiplicity,
            SourceRole = normalizedSourceRole,
            TargetRole = normalizedTargetRole,
            Stereotype = normalizedStereotype,
            IsDefaultFlow = normalizedIsDefaultFlow,
            ConditionExpression = normalizedConditionExpression,
            CrudFlags = normalizedCrudFlags,
            IsSystemOfRecord = normalizedIsSystemOfRecord
        };

        for (var i = 0; i < exchangedObjectIds.Count; i++)
        {
            relationship.ExchangedObjects.Add(new RelationshipExchangedObject
            {
                RelationshipId = relationshipId,
                ElementId = exchangedObjectIds[i],
                SortOrder = i
            });
        }

        ViewEdge? viewEdge = null;

        if (ElementTypes.IsJunction(source.Type.ElementType) || ElementTypes.IsJunction(target.Type.ElementType))
        {
            var rules = await RelationshipRuleService.ValidateJunctionChangesAsync(
                _db, projectId, [JunctionGraphRelationship.From(relationship)], null, ct);
            if (rules.Errors.FirstOrDefault() is { } violation)
                return BadRequest(new { message = violation.Message, code = violation.Code });
        }

        _db.ModelRelationships.Add(relationship);
        await _db.SaveChangesAsync(ct);

        if (hasAllViewEdgeFields)
        {
            viewEdge = new ViewEdge
            {
                Id = Guid.NewGuid(),
                ViewId = request.ViewId!.Value,
                RelationshipId = relationship.Id,
                SourceNodeId = request.SourceNodeId,
                TargetNodeId = request.TargetNodeId,
                SourceEdgeId = request.SourceEdgeId,
                TargetEdgeId = request.TargetEdgeId,
                SourceHandle = request.SourceHandle,
                TargetHandle = request.TargetHandle,
                WaypointsJson = DtoMapper.SerializeWaypoints(request.Waypoints)
            };

            _db.ViewEdges.Add(viewEdge);
            await _db.SaveChangesAsync(ct);
        }

        await tx.CommitAsync(ct);

        var relDto = relationship.ToDto();
        var edgeDto = viewEdge?.ToDto();

        await _notifier.RelationshipCreatedAsync(projectId, relDto, ct);
        if (edgeDto is not null)
        {
            await _notifier.ViewEdgeAddedAsync(projectId, edgeDto, ct);
        }

        return StatusCode(StatusCodes.Status201Created, new CreateRelationshipResponse(relDto, edgeDto));
    }

    [HttpPatch("{relationshipId:guid}")]
    public async Task<ActionResult<ModelRelationshipDto>> PatchRelationship(
        Guid projectId,
        Guid relationshipId,
        [FromBody] PatchRelationshipRequest request,
        CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;

        await using var graphTransaction = request.RelationshipType is not null
            ? await _db.Database.BeginTransactionAsync(ct) : null;
        if (graphTransaction is not null)
            await RelationshipRuleService.LockWorkspaceAsync(_db, projectId, ct);

        var rel = await _db.ModelRelationships
            .Include(r => r.ExchangedObjects)
            .SingleOrDefaultAsync(r => r.Id == relationshipId && r.ProjectId == projectId, ct);

        if (rel is null)
        {
            return NotFound(new { message = "Relationship not found." });
        }

        var source = await RelationshipEndpointResolver.ResolveAsync(_db, projectId, rel.SourceElementId, rel.SourceRelationshipId, ct);
        var target = await RelationshipEndpointResolver.ResolveAsync(_db, projectId, rel.TargetElementId, rel.TargetRelationshipId, ct);
        if (source is null || target is null)
            return BadRequest(new { message = "Die Endpunkte dieser Beziehung konnten nicht aufgelöst werden." });

        var owners = await _accessService.ResolveEffectivePackageOwnersAsync(projectId, ct);
        if (!source.CanAuthor(access, owners) && !target.CanAuthor(access, owners))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Keine Schreibberechtigung zum Bearbeiten dieser Beziehung."
            });
        }

        var newType = request.RelationshipType ?? rel.RelationshipType;
        var typeChanged = !string.Equals(newType, rel.RelationshipType, StringComparison.Ordinal);

        // When changing type, clear incompatible type-specific attributes unless explicitly supplied
        var newAccessType = request.AccessTypeSpecified
            ? request.AccessType
            : (typeChanged && newType != RelationshipTypes.Access ? null : rel.AccessType);

        var newInfluenceModifier = request.InfluenceModifierSpecified
            ? request.InfluenceModifier
            : (typeChanged && newType != RelationshipTypes.Influence ? null : rel.InfluenceModifier);

        var newIsDirected = request.IsDirectedSpecified
            ? request.IsDirected
            : (typeChanged && newType != RelationshipTypes.Association ? null : rel.IsDirected);

        var supportsMultiplicity = UmlRelationshipMatrix.MultiplicityRelationships.Contains(newType);

        var newSourceMultiplicity = request.SourceMultiplicitySpecified
            ? request.SourceMultiplicity
            : (typeChanged && !supportsMultiplicity ? null : rel.SourceMultiplicity);

        var newTargetMultiplicity = request.TargetMultiplicitySpecified
            ? request.TargetMultiplicity
            : (typeChanged && !supportsMultiplicity ? null : rel.TargetMultiplicity);

        var newSourceRole = request.SourceRoleSpecified
            ? request.SourceRole
            : (typeChanged && !supportsMultiplicity ? null : rel.SourceRole);

        var newTargetRole = request.TargetRoleSpecified
            ? request.TargetRole
            : (typeChanged && !supportsMultiplicity ? null : rel.TargetRole);

        var newStereotype = request.StereotypeSpecified
            ? request.Stereotype
            : rel.Stereotype;

        var newIsDefaultFlow = request.IsDefaultFlowSpecified
            ? request.IsDefaultFlow
            : (typeChanged && newType != RelationshipTypes.SequenceFlow ? null : rel.IsDefaultFlow);

        var newConditionExpression = request.ConditionExpressionSpecified
            ? request.ConditionExpression
            : (typeChanged && newType != RelationshipTypes.SequenceFlow ? null : rel.ConditionExpression);

        string? newCrudFlags;
        if (request.CrudFlagsSpecified)
        {
            newCrudFlags = string.IsNullOrWhiteSpace(request.CrudFlags) ? null : CrudFlags.Normalize(request.CrudFlags);
            if (!string.IsNullOrWhiteSpace(request.CrudFlags) && newCrudFlags is null)
            {
                return BadRequest(new { message = $"Invalid crudFlags '{request.CrudFlags}'. Allowed: any subset of the letters C, R, U, D." });
            }
            if (newCrudFlags is { Length: 0 }) newCrudFlags = null;
        }
        else
        {
            newCrudFlags = typeChanged && newType != RelationshipTypes.Access ? null : rel.CrudFlags;
        }

        var newIsSystemOfRecord = request.IsSystemOfRecordSpecified
            ? request.IsSystemOfRecord
            : (typeChanged && newType != RelationshipTypes.Access ? false : rel.IsSystemOfRecord);

        List<Guid>? desiredExchangedObjectIds = null;
        if (!string.Equals(newType, RelationshipTypes.Flow, StringComparison.Ordinal))
        {
            if (request.ExchangedObjectIdsSpecified && request.ExchangedObjectIds is { Count: > 0 })
            {
                return BadRequest(new { message = "exchangedObjectIds sind nur für Flow-Beziehungen zulässig." });
            }
            if (rel.ExchangedObjects.Count > 0)
            {
                desiredExchangedObjectIds = new List<Guid>();
            }
        }
        else if (request.ExchangedObjectIdsSpecified)
        {
            desiredExchangedObjectIds = DeduplicatePreserveOrder(request.ExchangedObjectIds);
            if (desiredExchangedObjectIds.Count > 0)
            {
                var exchangedError = await ValidateExchangedObjectIdsAsync(projectId, desiredExchangedObjectIds, ct);
                if (exchangedError is not null)
                {
                    return BadRequest(new { message = exchangedError });
                }
            }
        }

        if (!ArchiMateRelationshipEndpointRules.ValidateRelationship(
                source.Type,
                target.Type,
                newType,
                newAccessType,
                newInfluenceModifier,
                newIsDirected,
                out var validationError,
                out var allowedTypes,
                newSourceMultiplicity,
                newTargetMultiplicity,
                newSourceRole,
                newTargetRole,
                newStereotype,
                newIsDefaultFlow,
                newConditionExpression,
                newCrudFlags,
                newIsSystemOfRecord))
        {
            return BadRequest(new
            {
                message = validationError,
                allowedRelationshipTypes = allowedTypes
            });
        }

        if (typeChanged && (ElementTypes.IsJunction(source.Type.ElementType) || ElementTypes.IsJunction(target.Type.ElementType)))
        {
            var candidate = JunctionGraphRelationship.From(rel) with { RelationshipType = newType };
            var rules = await RelationshipRuleService.ValidateJunctionChangesAsync(_db, projectId, [candidate], null, ct);
            if (rules.Errors.FirstOrDefault() is { } violation)
                return BadRequest(new { message = violation.Message, code = violation.Code });
        }

        rel.RelationshipType = newType;
        if (request.Name is not null) rel.Name = request.Name;
        if (request.Description is not null) rel.Description = request.Description;
        rel.AccessType = newAccessType;
        rel.InfluenceModifier = newInfluenceModifier;
        rel.IsDirected = newIsDirected;
        rel.SourceMultiplicity = newSourceMultiplicity;
        rel.TargetMultiplicity = newTargetMultiplicity;
        rel.SourceRole = newSourceRole;
        rel.TargetRole = newTargetRole;
        rel.Stereotype = newStereotype;
        rel.IsDefaultFlow = newIsDefaultFlow;
        rel.ConditionExpression = newConditionExpression;
        rel.CrudFlags = newCrudFlags;
        rel.IsSystemOfRecord = newIsSystemOfRecord;

        if (desiredExchangedObjectIds is not null)
        {
            var desiredSet = desiredExchangedObjectIds.ToHashSet();
            var toRemove = rel.ExchangedObjects.Where(eo => !desiredSet.Contains(eo.ElementId)).ToList();
            foreach (var item in toRemove)
            {
                rel.ExchangedObjects.Remove(item);
                _db.RelationshipExchangedObjects.Remove(item);
            }

            var existingByElementId = rel.ExchangedObjects.ToDictionary(eo => eo.ElementId);
            for (var i = 0; i < desiredExchangedObjectIds.Count; i++)
            {
                var elementId = desiredExchangedObjectIds[i];
                if (existingByElementId.TryGetValue(elementId, out var existingEntry))
                {
                    existingEntry.SortOrder = i;
                }
                else
                {
                    rel.ExchangedObjects.Add(new RelationshipExchangedObject
                    {
                        RelationshipId = rel.Id,
                        ElementId = elementId,
                        SortOrder = i
                    });
                }
            }
        }

        await _db.SaveChangesAsync(ct);
        if (graphTransaction is not null) await graphTransaction.CommitAsync(ct);

        var dto = rel.ToDto();
        await _notifier.RelationshipUpdatedAsync(projectId, dto, ct);

        return Ok(dto);
    }

    [HttpDelete("{relationshipId:guid}")]
    public async Task<IActionResult> DeleteRelationship(Guid projectId, Guid relationshipId, CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await RelationshipRuleService.LockWorkspaceAsync(_db, projectId, ct);

        var relationship = await _db.ModelRelationships.AsNoTracking()
            .SingleOrDefaultAsync(r => r.Id == relationshipId && r.ProjectId == projectId, ct);
        if (relationship is null)
            return NotFound(new { message = "Relationship not found." });

        var source = await RelationshipEndpointResolver.ResolveAsync(
            _db, projectId, relationship.SourceElementId, relationship.SourceRelationshipId, ct);
        var target = await RelationshipEndpointResolver.ResolveAsync(
            _db, projectId, relationship.TargetElementId, relationship.TargetRelationshipId, ct);
        var owners = await _accessService.ResolveEffectivePackageOwnersAsync(projectId, ct);
        if (source?.CanAuthor(access, owners) != true && target?.CanAuthor(access, owners) != true)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Keine Schreibberechtigung zum Löschen dieser Beziehung."
            });
        }

        var relationshipIds = await RelationshipCascadeHelper.CollectRelationshipsAsync(_db, projectId, [relationshipId], ct);
        await CommentCleanupHelper.DeleteForTargetsAsync(_db, projectId, CommentTargetTypes.Relationship, relationshipIds, ct);
        await _db.ModelRelationships.Where(r => r.Id == relationshipId && r.ProjectId == projectId).ExecuteDeleteAsync(ct);

        await tx.CommitAsync(ct);
        foreach (var id in relationshipIds.AsEnumerable().Reverse())
            await _notifier.RelationshipDeletedAsync(projectId, id, ct);

        return NoContent();
    }

    private static List<Guid> DeduplicatePreserveOrder(IReadOnlyList<Guid>? ids)
    {
        if (ids is null || ids.Count == 0)
        {
            return new List<Guid>();
        }

        var result = new List<Guid>(ids.Count);
        var seen = new HashSet<Guid>();
        foreach (var id in ids)
        {
            if (seen.Add(id))
            {
                result.Add(id);
            }
        }
        return result;
    }

    private async Task<string?> ValidateExchangedObjectIdsAsync(
        Guid projectId,
        IReadOnlyList<Guid> elementIds,
        CancellationToken ct)
    {
        var found = await _db.ModelElements
            .AsNoTracking()
            .Where(e => e.ProjectId == projectId && elementIds.Contains(e.Id))
            .Select(e => new { e.Id, e.ElementType })
            .ToDictionaryAsync(e => e.Id, ct);

        foreach (var id in elementIds)
        {
            if (!found.TryGetValue(id, out var el))
            {
                return $"Das Element „{id:D}“ wurde in diesem Workspace nicht gefunden.";
            }

            if (!DataGovernanceElementTypes.IsSupported(el.ElementType))
            {
                return $"Element „{id:D}“ hat den Typ „{el.ElementType}“ und ist als ausgetauschtes Geschäftsobjekt/Datenobjekt nicht zulässig (erwartet: ArchiMate_BusinessObject oder ArchiMate_DataObject).";
            }
        }

        return null;
    }
}
