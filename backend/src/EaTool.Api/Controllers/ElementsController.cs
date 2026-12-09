using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Filters;
using EaTool.Api.Services;
using EaTool.Api.Services.Governance;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Controllers;

[ApiController]
[Authorize]
[RequireProjectAccess(ProjectAccessLevel.Edit)]
[Route("api/projects/{projectId:guid}/elements")]
public sealed class ElementsController : ControllerBase
{
    private readonly EaToolDbContext _db;
    private readonly CollaborationNotifier _notifier;
    private readonly ProjectAccessService _accessService;
    private readonly OwnershipService _ownership;
    private readonly SynchronizationPointService _syncPoints;

    public ElementsController(
        EaToolDbContext db,
        CollaborationNotifier notifier,
        ProjectAccessService accessService,
        OwnershipService ownership,
        SynchronizationPointService syncPoints)
    {
        _syncPoints = syncPoints;
        _db = db;
        _notifier = notifier;
        _accessService = accessService;
        _ownership = ownership;
    }

    [HttpPost]
    public async Task<ActionResult<ModelElementDto>> CreateElement(
        Guid projectId,
        [FromBody] CreateElementRequest request,
        CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;

        if (string.IsNullOrWhiteSpace(request.Title) && !ElementTypes.IsJunction(request.ElementType))
        {
            return BadRequest(new { message = "Element title is required." });
        }

        if (!ElementTypes.IsValid(request.ElementType))
        {
            return BadRequest(new { message = $"Invalid elementType '{request.ElementType}'. Allowed values: {string.Join(", ", ElementTypes.Allowed)}." });
        }

        var packageExists = await _db.Packages
            .AnyAsync(p => p.Id == request.PackageId && p.ProjectId == projectId, ct);
        if (!packageExists)
        {
            return BadRequest(new { message = "Package not found in this project." });
        }

        if (!await _accessService.CanEditPackageAsync(access, projectId, request.PackageId, ct))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Keine Schreibberechtigung für das ausgewählte Abteilungs-Package."
            });
        }

        if (request.Tags is not null && request.Tags.Any(t => string.IsNullOrWhiteSpace(t.Key)))
        {
            return BadRequest(new { message = "All element tags must have a non-empty key." });
        }

        if (request.OwnerUserId.HasValue)
        {
            var ownerError = OwnershipService.ValidateOwnerElementType(request.ElementType)
                ?? await _ownership.ValidateOwnerAsync(projectId, request.OwnerUserId.Value, ct);
            if (ownerError is not null)
            {
                return BadRequest(new { message = ownerError });
            }
        }

        var normalizedStereotype = string.IsNullOrWhiteSpace(request.Stereotype) ? null : request.Stereotype.Trim();
        if (normalizedStereotype is { Length: > 100 })
        {
            return BadRequest(new { message = "Stereotype cannot exceed 100 characters." });
        }

        if (!ExternalUrlValidator.TryNormalize(request.ExternalUrl, out var normalizedExternalUrl, out var urlError))
        {
            return BadRequest(new { message = urlError });
        }

        if (!DtoMapper.AreCompartmentLinesValid(request.Attributes, "attributes", out var attrError))
        {
            return BadRequest(new { message = attrError });
        }

        if (!DtoMapper.AreCompartmentLinesValid(request.Operations, "operations", out var opError))
        {
            return BadRequest(new { message = opError });
        }

        var normalizedBpmnEventDef = string.IsNullOrWhiteSpace(request.BpmnEventDefinition) ? null : request.BpmnEventDefinition.Trim();
        var normalizedBpmnLoop = string.IsNullOrWhiteSpace(request.BpmnLoopCharacteristic) ? null : request.BpmnLoopCharacteristic.Trim();
        var normalizedBpmnDataState = string.IsNullOrWhiteSpace(request.BpmnDataState) ? null : request.BpmnDataState.Trim();

        if (!BpmnRelationshipMatrix.ValidateElementProperties(
                request.ElementType,
                normalizedBpmnEventDef,
                request.BpmnIsInterrupting,
                normalizedBpmnLoop,
                request.BpmnIsForCompensation,
                request.BpmnIsAdHoc,
                request.BpmnIsExpanded,
                request.BpmnIsCollection,
                normalizedBpmnDataState,
                out var bpmnError))
        {
            return BadRequest(new { message = bpmnError });
        }

        var nextSortOrder =
            (await _db.ModelElements
                .Where(e => e.ProjectId == projectId && e.PackageId == request.PackageId)
                .Select(e => (int?)e.SortOrder)
                .MaxAsync(ct) ?? -1) + 1;

        var elementId = Guid.NewGuid();
        var element = new ModelElement
        {
            Id = elementId,
            ProjectId = projectId,
            PackageId = request.PackageId,
            ElementType = request.ElementType,
            Title = request.Title?.Trim() ?? string.Empty,
            Alias = request.Alias ?? string.Empty,
            Description = request.Description ?? string.Empty,
            Notes = request.Notes ?? string.Empty,
            ExternalUrl = normalizedExternalUrl,
            Stereotype = normalizedStereotype,
            AttributesJson = DtoMapper.SerializeStringList(request.Attributes),
            OperationsJson = DtoMapper.SerializeStringList(request.Operations),
            BpmnEventDefinition = normalizedBpmnEventDef,
            BpmnIsInterrupting = request.BpmnIsInterrupting,
            BpmnLoopCharacteristic = normalizedBpmnLoop,
            BpmnIsForCompensation = request.BpmnIsForCompensation,
            BpmnIsAdHoc = request.BpmnIsAdHoc,
            BpmnIsExpanded = request.BpmnIsExpanded,
            BpmnIsCollection = request.BpmnIsCollection,
            BpmnDataState = normalizedBpmnDataState,
            OwnerUserId = request.OwnerUserId,
            SortOrder = nextSortOrder,
            UpdatedAt = DateTime.UtcNow
        };

        if (request.Tags is not null)
        {
            for (var i = 0; i < request.Tags.Count; i++)
            {
                var tag = request.Tags[i];
                element.Tags.Add(new ElementTag
                {
                    Id = Guid.NewGuid(),
                    ElementId = elementId,
                    Key = tag.Key.Trim(),
                    Value = tag.Value ?? string.Empty,
                    SortOrder = i
                });
            }
        }

        _db.ModelElements.Add(element);
        await _db.SaveChangesAsync(ct);

        if (element.OwnerUserId.HasValue)
        {
            await _db.Entry(element).Reference(e => e.OwnerUser).LoadAsync(ct);
        }

        var dto = element.ToDto();
        await _notifier.ElementCreatedAsync(projectId, dto, ct);

        return StatusCode(StatusCodes.Status201Created, dto);
    }

    [HttpPatch("{elementId:guid}")]
    public async Task<ActionResult<ModelElementDto>> PatchElement(
        Guid projectId,
        Guid elementId,
        [FromBody] PatchElementRequest request,
        CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;

        await using var graphTransaction = request.ElementType is not null
            ? await _db.Database.BeginTransactionAsync(ct) : null;
        if (graphTransaction is not null)
            await RelationshipRuleService.LockWorkspaceAsync(_db, projectId, ct);

        // Concurrency isolation: ONLY touch ModelElements and ElementTags; never load or modify ViewNodes.
        var existing = await _db.ModelElements
            .AsNoTracking()
            .SingleOrDefaultAsync(e => e.Id == elementId && e.ProjectId == projectId, ct);

        if (existing is null)
        {
            return NotFound(new { message = "Element not found." });
        }

        if (existing.CatalogEntryId.HasValue) return Forbid();

        var owners = await _accessService.ResolveEffectivePackageOwnersAsync(projectId, ct);
        var hasPackageAuthority = access.CanEditPackageOwner(owners.GetValueOrDefault(existing.PackageId));
        if (!hasPackageAuthority && !access.IsEntityOwner(existing.OwnerUserId))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Dieses Stammelement wird von einer anderen Abteilung gepflegt und kann hier nicht geändert werden."
            });
        }

        // Personal owners of elements in foreign department packages may edit content only:
        // no package move, no type change, no owner reassignment.
        if (!hasPackageAuthority)
        {
            var movesPackage = request.PackageId.HasValue && request.PackageId.Value != existing.PackageId;
            var changesType = request.ElementType is not null &&
                !string.Equals(request.ElementType, existing.ElementType, StringComparison.Ordinal);
            var changesOwner = request.OwnerUserIdSpecified && request.OwnerUserId != existing.OwnerUserId;
            if (movesPackage || changesType || changesOwner)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    message = "Als Owner darfst du dieses Element inhaltlich pflegen, aber weder verschieben, den Typ ändern noch den Owner neu vergeben – das bleibt der zuständigen Abteilung vorbehalten."
                });
            }
        }

        var newTitle = existing.Title;
        if (request.Title is not null)
        {
            if (string.IsNullOrWhiteSpace(request.Title) && !ElementTypes.IsJunction(existing.ElementType))
            {
                return BadRequest(new { message = "Element title cannot be empty." });
            }

            newTitle = request.Title.Trim();
        }

        var newAlias = request.Alias ?? existing.Alias;
        var newDescription = request.Description ?? existing.Description;
        var newNotes = request.Notes ?? existing.Notes;
        string? newExternalUrl = existing.ExternalUrl;
        if (request.ExternalUrlSpecified)
        {
            if (!ExternalUrlValidator.TryNormalize(request.ExternalUrl, out newExternalUrl, out var urlError))
            {
                return BadRequest(new { message = urlError });
            }
        }
        var newStereotype = request.StereotypeSpecified
            ? (string.IsNullOrWhiteSpace(request.Stereotype) ? null : request.Stereotype.Trim())
            : existing.Stereotype;
        if (newStereotype is { Length: > 100 })
        {
            return BadRequest(new { message = "Stereotype cannot exceed 100 characters." });
        }

        if (!DtoMapper.AreCompartmentLinesValid(request.Attributes, "attributes", out var attrError))
        {
            return BadRequest(new { message = attrError });
        }

        if (!DtoMapper.AreCompartmentLinesValid(request.Operations, "operations", out var opError))
        {
            return BadRequest(new { message = opError });
        }

        var newAttributesJson = request.Attributes is not null
            ? DtoMapper.SerializeStringList(request.Attributes)
            : existing.AttributesJson;
        var newOperationsJson = request.Operations is not null
            ? DtoMapper.SerializeStringList(request.Operations)
            : existing.OperationsJson;

        var newPackageId = existing.PackageId;
        if (request.PackageId.HasValue)
        {
            var pkgExists = await _db.Packages
                .AsNoTracking()
                .AnyAsync(p => p.Id == request.PackageId.Value && p.ProjectId == projectId, ct);
            if (!pkgExists)
            {
                return BadRequest(new { message = "Target package not found in this project." });
            }

            if (!access.CanEditPackageOwner(owners.GetValueOrDefault(request.PackageId.Value)))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    message = "Keine Schreibberechtigung für das Ziel-Package."
                });
            }

            newPackageId = request.PackageId.Value;
        }

        var newElementType = existing.ElementType;
        var typeChanged = false;
        if (request.ElementType is not null)
        {
            if (!ElementTypes.IsValid(request.ElementType))
            {
                return BadRequest(new { message = $"Invalid elementType '{request.ElementType}'." });
            }

            if (!string.Equals(request.ElementType, existing.ElementType, StringComparison.Ordinal))
            {
                if (ElementTypes.IsJunction(request.ElementType) != ElementTypes.IsJunction(existing.ElementType))
                {
                    return BadRequest(new { message = "Du kannst bei einem Konnektor nur zwischen And Junction und Or Junction wechseln." });
                }

                typeChanged = true;
                if (string.Equals(existing.ElementType, ElementTypes.ArchiMateApplicationComponent, StringComparison.Ordinal) &&
                    await _db.ApplicationSuccessions.AnyAsync(
                        s => s.ProjectId == projectId && (s.PredecessorElementId == elementId || s.SuccessorElementId == elementId), ct))
                {
                    return BadRequest(new
                    {
                        message = $"Cannot change elementType to '{request.ElementType}' because the application is part of a succession (Nachfolgezuordnung). Remove the succession first."
                    });
                }
                var syncPointTypeError = await SynchronizationPointCleanupHelper.ValidateTypeChangeAsync(
                    _db, projectId, elementId, existing.ElementType, request.ElementType, ct);
                if (syncPointTypeError is not null)
                {
                    return BadRequest(new { message = syncPointTypeError });
                }
                var endpointError = await RelationshipRuleService.ValidateElementTypeChangeForRelationshipEndpointsAsync(
                    _db, projectId, elementId, request.ElementType, ct);
                if (endpointError is not null)
                    return BadRequest(new { message = endpointError });

                var incidentRels = await _db.ModelRelationships.ElementToElement()
                    .AsNoTracking()
                    .Where(r => r.ProjectId == projectId && (r.SourceElementId == elementId || r.TargetElementId == elementId))
                    .Select(r => new
                    {
                        r.Id,
                        r.RelationshipType,
                        r.SourceElementId,
                        r.TargetElementId,
                        SourceType = r.SourceElement!.ElementType,
                        TargetType = r.TargetElement!.ElementType
                    })
                    .ToListAsync(ct);

                foreach (var rel in incidentRels)
                {
                    var effectiveSourceType = rel.SourceElementId == elementId ? request.ElementType : rel.SourceType;
                    var effectiveTargetType = rel.TargetElementId == elementId ? request.ElementType : rel.TargetType;

                    if (!ArchiMateRelationshipMatrix.IsRelationshipAllowed(effectiveSourceType, effectiveTargetType, rel.RelationshipType))
                    {
                        return BadRequest(new
                        {
                            message = $"Cannot change elementType to '{request.ElementType}' because existing relationship '{rel.RelationshipType}' ({effectiveSourceType} -> {effectiveTargetType}) is not allowed by the metamodel."
                        });
                    }
                }

                var junctionEdges = incidentRels.Where(rel => ElementTypes.IsJunction(rel.SourceType) || ElementTypes.IsJunction(rel.TargetType))
                    .Select(rel => new JunctionGraphRelationship(rel.Id, rel.SourceElementId!.Value, rel.TargetElementId!.Value, rel.RelationshipType))
                    .ToList();
                if (junctionEdges.Count > 0)
                {
                    var rules = await RelationshipRuleService.ValidateJunctionChangesAsync(
                        _db, projectId, junctionEdges, new Dictionary<Guid, string> { [elementId] = request.ElementType }, ct);
                    if (rules.Errors.FirstOrDefault() is { } violation)
                        return BadRequest(new { message = violation.Message, code = violation.Code });
                }
            }

            newElementType = request.ElementType;
        }

        // Column-granular BPMN property resolution (preserves concurrent updates on untouched fields)
        var newBpmnEventDef = request.BpmnEventDefinitionSpecified
            ? (string.IsNullOrWhiteSpace(request.BpmnEventDefinition) ? null : request.BpmnEventDefinition.Trim())
            : (typeChanged && !BpmnRelationshipMatrix.EventElements.Contains(newElementType) ? null : existing.BpmnEventDefinition);

        var newBpmnIsInterrupting = request.BpmnIsInterruptingSpecified
            ? request.BpmnIsInterrupting
            : (typeChanged && newElementType is not (ElementTypes.BpmnStartEvent or ElementTypes.BpmnBoundaryEvent) ? null : existing.BpmnIsInterrupting);

        var newBpmnLoop = request.BpmnLoopCharacteristicSpecified
            ? (string.IsNullOrWhiteSpace(request.BpmnLoopCharacteristic) ? null : request.BpmnLoopCharacteristic.Trim())
            : (typeChanged && !BpmnRelationshipMatrix.ActivityElements.Contains(newElementType) ? null : existing.BpmnLoopCharacteristic);

        var newBpmnIsForCompensation = request.BpmnIsForCompensationSpecified
            ? request.BpmnIsForCompensation
            : (typeChanged && !BpmnRelationshipMatrix.ActivityElements.Contains(newElementType) ? null : existing.BpmnIsForCompensation);

        var newBpmnIsAdHoc = request.BpmnIsAdHocSpecified
            ? request.BpmnIsAdHoc
            : (typeChanged && !BpmnRelationshipMatrix.SubProcessElements.Contains(newElementType) ? null : existing.BpmnIsAdHoc);

        var newBpmnIsExpanded = request.BpmnIsExpandedSpecified
            ? request.BpmnIsExpanded
            : (typeChanged && !BpmnRelationshipMatrix.SubProcessElements.Contains(newElementType) && newElementType != ElementTypes.BpmnPool ? null : existing.BpmnIsExpanded);

        var newBpmnIsCollection = request.BpmnIsCollectionSpecified
            ? request.BpmnIsCollection
            : (typeChanged && newElementType is not (ElementTypes.BpmnDataObject or ElementTypes.BpmnDataInput or ElementTypes.BpmnDataOutput) ? null : existing.BpmnIsCollection);

        var newBpmnDataState = request.BpmnDataStateSpecified
            ? (string.IsNullOrWhiteSpace(request.BpmnDataState) ? null : request.BpmnDataState.Trim())
            : (typeChanged && !BpmnRelationshipMatrix.DataElements.Contains(newElementType) ? null : existing.BpmnDataState);

        if (!BpmnRelationshipMatrix.ValidateElementProperties(
                newElementType,
                newBpmnEventDef,
                newBpmnIsInterrupting,
                newBpmnLoop,
                newBpmnIsForCompensation,
                newBpmnIsAdHoc,
                newBpmnIsExpanded,
                newBpmnIsCollection,
                newBpmnDataState,
                out var bpmnError))
        {
            return BadRequest(new { message = bpmnError });
        }

        if (request.Tags is not null && request.Tags.Any(t => string.IsNullOrWhiteSpace(t.Key)))
        {
            return BadRequest(new { message = "All element tags must have a non-empty key." });
        }

        var newOwnerUserId = request.OwnerUserIdSpecified ? request.OwnerUserId : existing.OwnerUserId;
        if (request.OwnerUserIdSpecified && request.OwnerUserId.HasValue && request.OwnerUserId != existing.OwnerUserId)
        {
            var ownerError = OwnershipService.ValidateOwnerElementType(newElementType)
                ?? await _ownership.ValidateOwnerAsync(projectId, request.OwnerUserId.Value, ct);
            if (ownerError is not null)
            {
                return BadRequest(new { message = ownerError });
            }
        }

        // Changing to a non owner-relevant type silently clears the personal owner.
        var clearOwnerDueToType = typeChanged && !OwnerRelevantElementTypes.IsSupported(newElementType) && newOwnerUserId.HasValue;
        if (clearOwnerDueToType)
        {
            newOwnerUserId = null;
        }
        var writeOwner = request.OwnerUserIdSpecified || clearOwnerDueToType;

        var updatedAt = DateTime.UtcNow;

        // Build column-granular update: ONLY write columns that were actually specified in the PATCH
        // (or cleared due to elementType change) so concurrent users editing different properties never overwrite each other.
        async Task ExecuteColumnGranularUpdateAsync()
        {
            var query = _db.ModelElements.Where(e => e.Id == elementId && e.ProjectId == projectId);
            await query.ExecuteUpdateAsync(setters =>
            {
                setters.SetProperty(e => e.UpdatedAt, updatedAt);
                if (request.Title is not null) setters.SetProperty(e => e.Title, newTitle);
                if (request.Alias is not null) setters.SetProperty(e => e.Alias, newAlias);
                if (request.Description is not null) setters.SetProperty(e => e.Description, newDescription);
                if (request.Notes is not null) setters.SetProperty(e => e.Notes, newNotes);
                if (request.ExternalUrlSpecified) setters.SetProperty(e => e.ExternalUrl, newExternalUrl);
                if (request.PackageId.HasValue) setters.SetProperty(e => e.PackageId, newPackageId);
                if (request.ElementType is not null) setters.SetProperty(e => e.ElementType, newElementType);
                if (request.StereotypeSpecified) setters.SetProperty(e => e.Stereotype, newStereotype);
                if (request.Attributes is not null) setters.SetProperty(e => e.AttributesJson, newAttributesJson);
                if (request.Operations is not null) setters.SetProperty(e => e.OperationsJson, newOperationsJson);
                if (request.BpmnEventDefinitionSpecified || typeChanged) setters.SetProperty(e => e.BpmnEventDefinition, newBpmnEventDef);
                if (request.BpmnIsInterruptingSpecified || typeChanged) setters.SetProperty(e => e.BpmnIsInterrupting, newBpmnIsInterrupting);
                if (request.BpmnLoopCharacteristicSpecified || typeChanged) setters.SetProperty(e => e.BpmnLoopCharacteristic, newBpmnLoop);
                if (request.BpmnIsForCompensationSpecified || typeChanged) setters.SetProperty(e => e.BpmnIsForCompensation, newBpmnIsForCompensation);
                if (request.BpmnIsAdHocSpecified || typeChanged) setters.SetProperty(e => e.BpmnIsAdHoc, newBpmnIsAdHoc);
                if (request.BpmnIsExpandedSpecified || typeChanged) setters.SetProperty(e => e.BpmnIsExpanded, newBpmnIsExpanded);
                if (request.BpmnIsCollectionSpecified || typeChanged) setters.SetProperty(e => e.BpmnIsCollection, newBpmnIsCollection);
                if (request.BpmnDataStateSpecified || typeChanged) setters.SetProperty(e => e.BpmnDataState, newBpmnDataState);
                if (writeOwner) setters.SetProperty(e => e.OwnerUserId, newOwnerUserId);
                if (typeChanged && !TechnologyElementTypes.IsSupported(newElementType))
                {
                    setters.SetProperty(e => e.VendorSupportEndDate, (DateOnly?)null);
                    setters.SetProperty(e => e.TechnologyStandardStatus, (string?)null);
                    setters.SetProperty(e => e.TechnologyAnnualCost, (decimal?)null);
                }
                if (typeChanged && !DataGovernanceElementTypes.IsSupported(newElementType))
                {
                    setters.SetProperty(e => e.DataGranularity, (string?)null);
                    setters.SetProperty(e => e.DataClassification, (string?)null);
                    setters.SetProperty(e => e.DataContainsPersonalData, (bool?)null);
                    setters.SetProperty(e => e.DataIsSensitive, (bool?)null);
                    setters.SetProperty(e => e.DataSensitiveCategory, (string?)null);
                    setters.SetProperty(e => e.DataLegalBasis, (string?)null);
                    setters.SetProperty(e => e.DataRetentionMonths, (int?)null);
                    setters.SetProperty(e => e.DataRetentionTrigger, (string?)null);
                    setters.SetProperty(e => e.DataDeletionMechanism, (string?)null);
                    setters.SetProperty(e => e.DataResidency, (string?)null);
                    setters.SetProperty(e => e.DataConfidentiality, (string?)null);
                    setters.SetProperty(e => e.DataIntegrity, (string?)null);
                    setters.SetProperty(e => e.DataAvailability, (string?)null);
                    setters.SetProperty(e => e.DataStewardUserId, (Guid?)null);
                    setters.SetProperty(e => e.DataSystemOfRecordElementId, (Guid?)null);
                }
            }, ct);
        }

        var clearsExchangedObjects = typeChanged &&
            DataGovernanceElementTypes.IsSupported(existing.ElementType) &&
            !DataGovernanceElementTypes.IsSupported(newElementType);
        var affectedFlowRelIds = new List<Guid>();

        if (request.Tags is not null || clearsExchangedObjects)
        {
            await using var tx = graphTransaction is null ? await _db.Database.BeginTransactionAsync(ct) : null;

            await ExecuteColumnGranularUpdateAsync();

            if (request.Tags is not null)
            {
                await _db.ElementTags
                    .Where(t => t.ElementId == elementId)
                    .ExecuteDeleteAsync(ct);

                if (request.Tags.Count > 0)
                {
                    var newTags = request.Tags.Select((t, i) => new ElementTag
                    {
                        Id = Guid.NewGuid(),
                        ElementId = elementId,
                        Key = t.Key.Trim(),
                        Value = t.Value ?? string.Empty,
                        SortOrder = i
                    }).ToList();

                    _db.ElementTags.AddRange(newTags);
                    await _db.SaveChangesAsync(ct);
                }
            }

            if (clearsExchangedObjects)
            {
                affectedFlowRelIds = await _db.RelationshipExchangedObjects
                    .AsNoTracking()
                    .Where(eo => eo.ElementId == elementId && eo.Relationship!.ProjectId == projectId)
                    .Select(eo => eo.RelationshipId)
                    .Distinct()
                    .ToListAsync(ct);

                if (affectedFlowRelIds.Count > 0)
                {
                    await _db.RelationshipExchangedObjects
                        .Where(eo => eo.ElementId == elementId && affectedFlowRelIds.Contains(eo.RelationshipId))
                        .ExecuteDeleteAsync(ct);
                }
            }

            if (tx is not null) await tx.CommitAsync(ct);
        }
        else
        {
            await ExecuteColumnGranularUpdateAsync();
        }

        if (graphTransaction is not null) await graphTransaction.CommitAsync(ct);

        var updated = await _db.ModelElements
            .AsNoTracking()
            .Include(e => e.Tags)
            .Include(e => e.LastReviewedByUser)
            .Include(e => e.OwnerUser)
            .SingleAsync(e => e.Id == elementId && e.ProjectId == projectId, ct);

        var dto = updated.ToDto();
        await _notifier.ElementUpdatedAsync(projectId, dto, ct);

        if (affectedFlowRelIds.Count > 0)
        {
            var affectedRels = await _db.ModelRelationships
                .AsNoTracking()
                .Include(r => r.ExchangedObjects)
                .Where(r => r.ProjectId == projectId && affectedFlowRelIds.Contains(r.Id))
                .ToListAsync(ct);
            foreach (var affectedRel in affectedRels)
            {
                await _notifier.RelationshipUpdatedAsync(projectId, affectedRel.ToDto(), ct);
            }
        }

        if (typeChanged && existing.ElementType == ElementTypes.ArchiMateDeliverable)
        {
            var affected = await SynchronizationPointCleanupHelper.ClearDeliverableReferencesAsync(_db, projectId, elementId, ct);
            await _syncPoints.BroadcastForElementsAsync(projectId, affected, ct);
        }

        return Ok(dto);
    }

    [HttpDelete("{elementId:guid}")]
    public async Task<IActionResult> DeleteElement(Guid projectId, Guid elementId, [FromServices] EaTool.Api.Services.Portfolio.PortfolioService portfolioService, CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;

        var elementInfo = await _db.ModelElements
            .AsNoTracking()
            .Where(e => e.Id == elementId && e.ProjectId == projectId)
            .Select(e => new { e.Id, e.PackageId, e.CatalogEntryId })
            .SingleOrDefaultAsync(ct);

        if (elementInfo is null)
        {
            return NotFound(new { message = "Element not found." });
        }

        if (elementInfo.CatalogEntryId.HasValue)
            return Conflict(new { message = "Bitte die Referenz über den Mandantenkatalog lösen." });
        if (await _db.CatalogEntries.AnyAsync(e => e.SourceElementId == elementId, ct))
            return Conflict(new { message = "Bitte zuerst die Veröffentlichung zurücknehmen." });

        var owners = await _accessService.ResolveEffectivePackageOwnersAsync(projectId, ct);
        var elementOwnerTeamId = owners.GetValueOrDefault(elementInfo.PackageId);
        if (!access.CanEditPackageOwner(elementOwnerTeamId))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Dieses Stammelement wird von einer anderen Abteilung gepflegt und kann nicht gelöscht werden."
            });
        }

        // Protect locked views and Approved views of other departments from silent element deletion
        var referencingViews = await _db.ViewNodes
            .AsNoTracking()
            .Where(n => n.ElementId == elementId && n.View!.ProjectId == projectId)
            .Select(n => new { n.View!.Id, n.View.Name, n.View.PackageId, n.View.Status, n.View.IsLocked })
            .Distinct()
            .ToListAsync(ct);

        var blockingViews = referencingViews
            .Where(v =>
                v.IsLocked ||
                (string.Equals(v.Status, ViewStatuses.Approved, StringComparison.Ordinal) &&
                 owners.GetValueOrDefault(v.PackageId) != elementOwnerTeamId))
            .Select(v => v.Name)
            .Distinct(StringComparer.Ordinal)
            .Take(5)
            .ToList();

        if (blockingViews.Count > 0)
        {
            return Conflict(new
            {
                message = $"Das Element wird in geschützten bzw. freigegebenen Views anderer Abteilungen verwendet ({string.Join(", ", blockingViews)}) und kann daher nicht gelöscht werden."
            });
        }

        var plateauConflict = await SynchronizationPointCleanupHelper.FindBlockingPlateauReferenceAsync(_db, projectId, [elementId], ct);
        if (plateauConflict is not null)
        {
            return Conflict(new { message = plateauConflict });
        }

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await RelationshipRuleService.LockWorkspaceAsync(_db, projectId, ct);

        var nodesToDelete = await _db.ViewNodes
            .Where(n => n.ElementId == elementId)
            .ToListAsync(ct);
        var nodeIds = nodesToDelete.Select(n => n.Id).ToList();
        var reparentedChildren = new List<ViewNodeDto>();

        var relIds = await _db.ModelRelationships
            .Where(r => r.ProjectId == projectId && (r.SourceElementId == elementId || r.TargetElementId == elementId))
            .Select(r => r.Id)
            .ToListAsync(ct);
        relIds = await RelationshipCascadeHelper.CollectRelationshipsAsync(_db, projectId, relIds, ct);

        var affectedFlowRelIds = await _db.RelationshipExchangedObjects
            .AsNoTracking()
            .Where(eo => eo.ElementId == elementId &&
                         eo.Relationship!.ProjectId == projectId &&
                         !relIds.Contains(eo.RelationshipId))
            .Select(eo => eo.RelationshipId)
            .Distinct()
            .ToListAsync(ct);

        await _db.RelationshipExchangedObjects
            .Where(eo => eo.ElementId == elementId || relIds.Contains(eo.RelationshipId))
            .ExecuteDeleteAsync(ct);

        if (relIds.Count > 0)
        {
            await _db.ViewEdges.Where(e => relIds.Contains(e.RelationshipId)).ExecuteDeleteAsync(ct);
        }

        if (nodeIds.Count > 0)
        {
            // Promote any direct child nodes (e.g. tasks inside a deleted Pool/Lane) preserving absolute coordinates
            var childNodes = await _db.ViewNodes
                .Where(n => n.ParentNodeId.HasValue && nodeIds.Contains(n.ParentNodeId.Value) && !nodeIds.Contains(n.Id))
                .ToListAsync(ct);

            if (childNodes.Count > 0)
            {
                var deletedById = nodesToDelete.ToDictionary(n => n.Id);
                foreach (var child in childNodes)
                {
                    var parent = deletedById[child.ParentNodeId!.Value];
                    child.X += parent.X;
                    child.Y += parent.Y;
                    child.ParentNodeId = parent.ParentNodeId.HasValue && !nodeIds.Contains(parent.ParentNodeId.Value)
                        ? parent.ParentNodeId
                        : null;
                }
                await _db.SaveChangesAsync(ct);
                reparentedChildren = childNodes.Select(c => c.ToDto()).ToList();
            }

            await _db.ViewEdges.Where(e => nodeIds.Contains(e.SourceNodeId!.Value) || nodeIds.Contains(e.TargetNodeId!.Value)).ExecuteDeleteAsync(ct);
            await _db.ViewNodes.Where(n => nodeIds.Contains(n.Id)).ExecuteDeleteAsync(ct);
        }

        if (relIds.Count > 0)
        {
            await CommentCleanupHelper.DeleteForTargetsAsync(_db, projectId, CommentTargetTypes.Relationship, relIds, ct);
            await _db.ModelRelationships.Where(r => relIds.Contains(r.Id)).ExecuteDeleteAsync(ct);
        }

        await CommentCleanupHelper.DeleteForTargetsAsync(_db, projectId, CommentTargetTypes.Element, [elementId], ct);
        await _db.PortfolioConfigs
            .Where(c => c.ProjectId == projectId && c.ActivePlateauElementId == elementId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.ActivePlateauElementId, (Guid?)null), ct);
        await _db.ApplicationPlateauStatuses
            .Where(s => s.ProjectId == projectId && (s.ElementId == elementId || s.PlateauElementId == elementId))
            .ExecuteDeleteAsync(ct);
        await _db.ApplicationExceptions
            .Where(ex => ex.ProjectId == projectId && ex.LinkedElementId == elementId)
            .ExecuteUpdateAsync(s => s.SetProperty(ex => ex.LinkedElementId, (Guid?)null), ct);
        await _db.ApplicationExceptions
            .Where(ex => ex.ProjectId == projectId && ex.ElementId == elementId)
            .ExecuteDeleteAsync(ct);
        var successionCounterparts = await _db.ApplicationSuccessions
            .Where(sx => sx.ProjectId == projectId && (sx.PredecessorElementId == elementId || sx.SuccessorElementId == elementId))
            .Select(sx => sx.PredecessorElementId == elementId ? sx.SuccessorElementId : sx.PredecessorElementId)
            .Distinct()
            .ToListAsync(ct);
        await _db.ApplicationSuccessions
            .Where(sx => sx.ProjectId == projectId && (sx.PredecessorElementId == elementId || sx.SuccessorElementId == elementId))
            .ExecuteDeleteAsync(ct);
        await SynchronizationPointCleanupHelper.CleanupForDeletedElementsAsync(_db, projectId, [elementId], ct);
        await _db.ElementTags.Where(t => t.ElementId == elementId).ExecuteDeleteAsync(ct);
        await _db.ModelElements.Where(e => e.Id == elementId && e.ProjectId == projectId).ExecuteDeleteAsync(ct);

        await tx.CommitAsync(ct);
        foreach (var childDto in reparentedChildren)
        {
            await _notifier.ViewNodeMovedAsync(projectId, childDto, ct);
        }
        await _notifier.ElementDeletedAsync(projectId, elementId, ct);
        if (affectedFlowRelIds.Count > 0)
        {
            var affectedRels = await _db.ModelRelationships
                .AsNoTracking()
                .Include(r => r.ExchangedObjects)
                .Where(r => r.ProjectId == projectId && affectedFlowRelIds.Contains(r.Id))
                .ToListAsync(ct);
            foreach (var affectedRel in affectedRels)
            {
                await _notifier.RelationshipUpdatedAsync(projectId, affectedRel.ToDto(), ct);
            }
        }
        if (successionCounterparts.Count > 0)
        {
            var actingName = User.FindFirst(System.Security.Claims.ClaimTypes.Name)?.Value ?? string.Empty;
            await portfolioService.BroadcastApplicationItemsAsync(projectId, successionCounterparts, access, actingName, ct);
        }

        return NoContent();
    }
}
