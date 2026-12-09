using System.Security.Claims;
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
[Route("api/projects/{projectId:guid}/views")]
public sealed class ViewsController : ControllerBase
{
    private const double DefaultNodeWidth = 220;
    private const double DefaultNodeHeight = 100;

    internal static (double Width, double Height) GetDefaultSizeForElementType(string elementType)
    {
        if (ElementTypes.IsJunction(elementType)) return (20, 20);

        if (BpmnRelationshipMatrix.IsBpmnElement(elementType))
        {
            return BpmnRelationshipMatrix.GetDefaultNodeSize(elementType);
        }

        return elementType switch
        {
            ElementTypes.UmlExecutionSpecification => (22, 100),
            ElementTypes.UmlLifeline => (205, 180),
            _ => (DefaultNodeWidth, DefaultNodeHeight)
        };
    }

    private readonly EaToolDbContext _db;
    private readonly ViewpointService _viewpoints;
    private readonly CollaborationNotifier _notifier;
    private readonly ProjectAccessService _accessService;
    private readonly OwnershipService _ownership;

    public ViewsController(
        EaToolDbContext db,
        ViewpointService viewpoints,
        CollaborationNotifier notifier,
        ProjectAccessService accessService,
        OwnershipService ownership)
    {
        _db = db;
        _viewpoints = viewpoints;
        _notifier = notifier;
        _accessService = accessService;
        _ownership = ownership;
    }

    private ProjectAccessResult CurrentAccess =>
        HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;

    private Guid? CurrentUserId
    {
        get
        {
            var raw = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
            return Guid.TryParse(raw, out var id) ? id : null;
        }
    }

    private async Task<ActionResult?> CheckViewWritePermissionAsync(
        Guid projectId,
        Guid viewId,
        CancellationToken ct,
        bool allowWhenLocked = false,
        bool requirePackageAuthority = false)
    {
        var viewInfo = await _db.DiagramViews
            .AsNoTracking()
            .Where(v => v.Id == viewId && v.ProjectId == projectId)
            .Select(v => new { v.Id, v.PackageId, v.IsLocked, v.OwnerUserId })
            .SingleOrDefaultAsync(ct);

        if (viewInfo is null)
        {
            return NotFound(new { message = "View not found." });
        }

        // Personal view owners (Editors) may maintain nodes/edges/layout of their view even in foreign
        // department packages; deleting the view still requires package authority.
        var allowed = requirePackageAuthority
            ? await _accessService.CanEditPackageAsync(CurrentAccess, projectId, viewInfo.PackageId, ct)
            : await _accessService.CanEditEntityContentAsync(CurrentAccess, projectId, viewInfo.PackageId, viewInfo.OwnerUserId, ct);
        if (!allowed)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Diese View wird von einer anderen Abteilung gepflegt und ist für dich schreibgeschützt."
            });
        }

        if (!allowWhenLocked && viewInfo.IsLocked)
        {
            return Conflict(new
            {
                message = "Die View ist schreibgeschützt. Bitte hebe zuerst den Schreibschutz auf."
            });
        }

        return null;
    }

    private Task TouchViewUpdatedAsync(Guid viewId, CancellationToken ct) =>
        _db.DiagramViews
            .Where(v => v.Id == viewId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(v => v.UpdatedAt, DateTime.UtcNow)
                .SetProperty(v => v.UpdatedByUserId, CurrentUserId), ct);

    [HttpPost]
    public async Task<ActionResult<DiagramViewDto>> CreateView(
        Guid projectId,
        [FromBody] CreateViewRequest request,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return BadRequest(new { message = "View name is required." });
        }

        if (!ViewTypes.IsValid(request.ViewType))
        {
            return BadRequest(new { message = $"Invalid viewType '{request.ViewType}'. Allowed values: {string.Join(", ", ViewTypes.Allowed)}." });
        }

        var status = string.IsNullOrWhiteSpace(request.Status) ? ViewStatuses.Draft : request.Status.Trim();
        if (!ViewStatuses.IsValid(status))
        {
            return BadRequest(new { message = $"Invalid status '{status}'. Allowed values: {string.Join(", ", ViewStatuses.Allowed)}." });
        }

        var packageExists = await _db.Packages
            .AsNoTracking()
            .AnyAsync(p => p.Id == request.PackageId && p.ProjectId == projectId, ct);
        if (!packageExists)
        {
            return BadRequest(new { message = "Package not found in this project." });
        }

        if (!await _accessService.CanEditPackageAsync(CurrentAccess, projectId, request.PackageId, ct))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Keine Schreibberechtigung für das ausgewählte Abteilungs-Package."
            });
        }

        if (request.OwnerUserId.HasValue)
        {
            var ownerError = await _ownership.ValidateOwnerAsync(projectId, request.OwnerUserId.Value, ct);
            if (ownerError is not null)
            {
                return BadRequest(new { message = ownerError });
            }
        }

        var lockViewpoints = request.ViewpointId is { } id && !ArchiMateExampleViewpoints.ById.ContainsKey(id);
        await using var viewpointTx = lockViewpoints ? await _db.Database.BeginTransactionAsync(ct) : null;
        if (lockViewpoints) await _viewpoints.LockWorkspaceTenantAsync(projectId, ct);

        var viewpointError = await _viewpoints.ValidateAssignmentAsync(projectId, request.ViewpointId, request.ViewType, ct);
        if (viewpointError is not null) return BadRequest(new { message = viewpointError });

        var shortCode = await ViewShortCodeGenerator.GenerateUniqueAsync(_db, ct: ct);
        var nextSortOrder =
            (await _db.DiagramViews
                .Where(v => v.ProjectId == projectId && v.PackageId == request.PackageId)
                .Select(v => (int?)v.SortOrder)
                .MaxAsync(ct) ?? -1) + 1;

        var view = new DiagramView
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            PackageId = request.PackageId,
            ShortCode = shortCode,
            Name = request.Name.Trim(),
            ViewType = request.ViewType,
            Description = request.Description ?? string.Empty,
            Status = status,
            IsLocked = false,
            UpdatedAt = DateTime.UtcNow,
            UpdatedByUserId = CurrentUserId,
            OwnerUserId = request.OwnerUserId,
            ViewpointId = request.ViewpointId,
            SortOrder = nextSortOrder
        };

        _db.DiagramViews.Add(view);
        await _db.SaveChangesAsync(ct);
        if (viewpointTx is not null) await viewpointTx.CommitAsync(ct);

        if (view.UpdatedByUserId.HasValue)
        {
            await _db.Entry(view).Reference(v => v.UpdatedByUser).LoadAsync(ct);
        }
        if (view.OwnerUserId.HasValue)
        {
            await _db.Entry(view).Reference(v => v.OwnerUser).LoadAsync(ct);
        }

        var dto = view.ToDto();
        await _notifier.ViewCreatedAsync(projectId, dto, ct);

        return StatusCode(StatusCodes.Status201Created, dto);
    }

    [HttpPatch("{viewId:guid}")]
    public async Task<ActionResult<DiagramViewDto>> PatchView(
        Guid projectId,
        Guid viewId,
        [FromBody] PatchViewRequest request,
        CancellationToken ct)
    {
        await using var viewpointTx = request.ViewpointIdSpecified ? await _db.Database.BeginTransactionAsync(ct) : null;
        if (viewpointTx is not null) await _viewpoints.LockWorkspaceTenantAsync(projectId, ct);

        var view = await _db.DiagramViews
            .AsSplitQuery()
            .Include(v => v.Nodes)
            .Include(v => v.Edges)
            .Include(v => v.UpdatedByUser)
            .Include(v => v.OwnerUser)
            .SingleOrDefaultAsync(v => v.Id == viewId && v.ProjectId == projectId, ct);

        if (view is null)
        {
            return NotFound(new { message = "View not found." });
        }

        var owners = await _accessService.ResolveEffectivePackageOwnersAsync(projectId, ct);
        var hasPackageAuthority = CurrentAccess.CanEditPackageOwner(owners.GetValueOrDefault(view.PackageId));
        if (!hasPackageAuthority && !CurrentAccess.IsEntityOwner(view.OwnerUserId))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Diese View wird von einer anderen Abteilung gepflegt und kann nicht geändert werden."
            });
        }

        var ownerChanges = request.OwnerUserIdSpecified && request.OwnerUserId != view.OwnerUserId;
        if (!hasPackageAuthority &&
            ((request.PackageId.HasValue && request.PackageId.Value != view.PackageId) || ownerChanges))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Als Owner darfst du diese View pflegen, aber weder verschieben noch den Owner neu vergeben – das bleibt der zuständigen Abteilung vorbehalten."
            });
        }

        if (ownerChanges && request.OwnerUserId.HasValue)
        {
            var ownerError = await _ownership.ValidateOwnerAsync(projectId, request.OwnerUserId.Value, ct);
            if (ownerError is not null)
            {
                return BadRequest(new { message = ownerError });
            }
        }

        var viewpointChanges = request.ViewpointIdSpecified && request.ViewpointId != view.ViewpointId;
        var hasStructuralMetaChange =
            viewpointChanges ||
            request.Name is not null ||
            request.Description is not null ||
            (request.PackageId.HasValue && request.PackageId.Value != view.PackageId) ||
            request.SortOrder.HasValue;

        // Allow toggling lock/status even when locked; block structural/metadata edits while locked unless unlocking in same request
        var effectiveLockedAfter = request.IsLocked ?? view.IsLocked;
        if (view.IsLocked && effectiveLockedAfter && hasStructuralMetaChange)
        {
            return Conflict(new
            {
                message = "Die View ist schreibgeschützt. Bitte hebe zuerst den Schreibschutz auf."
            });
        }

        if (viewpointChanges)
        {
            var viewpointError = await _viewpoints.ValidateAssignmentAsync(projectId, request.ViewpointId, view.ViewType, ct);
            if (viewpointError is not null) return BadRequest(new { message = viewpointError });

            view.ViewpointId = request.ViewpointId;
        }

        if (request.Status is not null)
        {
            var trimmedStatus = request.Status.Trim();
            if (!ViewStatuses.IsValid(trimmedStatus))
            {
                return BadRequest(new { message = $"Invalid status '{request.Status}'. Allowed values: {string.Join(", ", ViewStatuses.Allowed)}." });
            }

            view.Status = trimmedStatus;
        }

        if (request.IsLocked.HasValue)
        {
            view.IsLocked = request.IsLocked.Value;
        }

        if (request.Name is not null)
        {
            if (string.IsNullOrWhiteSpace(request.Name))
            {
                return BadRequest(new { message = "View name cannot be empty." });
            }

            view.Name = request.Name.Trim();
        }

        if (request.Description is not null)
        {
            view.Description = request.Description;
        }

        if (request.PackageId.HasValue && request.PackageId.Value != view.PackageId)
        {
            var packageExists = await _db.Packages
                .AsNoTracking()
                .AnyAsync(p => p.Id == request.PackageId.Value && p.ProjectId == projectId, ct);
            if (!packageExists)
            {
                return BadRequest(new { message = "Target package not found in this project." });
            }

            if (!CurrentAccess.CanEditPackageOwner(owners.GetValueOrDefault(request.PackageId.Value)))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    message = "Keine Schreibberechtigung für das Ziel-Package."
                });
            }

            view.PackageId = request.PackageId.Value;
        }

        if (request.SortOrder.HasValue)
        {
            view.SortOrder = request.SortOrder.Value;
        }

        if (ownerChanges)
        {
            view.OwnerUserId = request.OwnerUserId;
        }

        view.UpdatedAt = DateTime.UtcNow;
        view.UpdatedByUserId = CurrentUserId;

        await _db.SaveChangesAsync(ct);
        if (viewpointTx is not null) await viewpointTx.CommitAsync(ct);

        if (view.UpdatedByUserId.HasValue)
        {
            await _db.Entry(view).Reference(v => v.UpdatedByUser).LoadAsync(ct);
        }
        if (view.OwnerUserId.HasValue)
        {
            await _db.Entry(view).Reference(v => v.OwnerUser).LoadAsync(ct);
        }

        var dto = view.ToDto();
        await _notifier.ViewUpdatedAsync(projectId, dto, ct);

        return Ok(dto);
    }

    [HttpPost("{viewId:guid}/duplicate")]
    public async Task<ActionResult<DiagramViewDto>> DuplicateView(
        Guid projectId,
        Guid viewId,
        [FromBody] DuplicateViewRequest? request,
        CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _viewpoints.LockWorkspaceTenantAsync(projectId, ct);

        var sourceView = await _db.DiagramViews
            .AsNoTracking()
            .AsSplitQuery()
            .Include(v => v.Nodes)
            .Include(v => v.Edges)
            .SingleOrDefaultAsync(v => v.Id == viewId && v.ProjectId == projectId, ct);

        if (sourceView is null)
        {
            return NotFound(new { message = "View not found." });
        }

        var targetPackageId = request?.PackageId ?? sourceView.PackageId;
        if (targetPackageId != sourceView.PackageId)
        {
            var pkgExists = await _db.Packages
                .AsNoTracking()
                .AnyAsync(p => p.Id == targetPackageId && p.ProjectId == projectId, ct);
            if (!pkgExists)
            {
                return BadRequest(new { message = "Target package not found in this project." });
            }
        }

        if (!await _accessService.CanEditPackageAsync(CurrentAccess, projectId, targetPackageId, ct))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Keine Schreibberechtigung für das Ziel-Package."
            });
        }

        var newName = string.IsNullOrWhiteSpace(request?.Name)
            ? $"{sourceView.Name} (Kopie)"
            : request.Name.Trim();
        if (newName.Length > 200)
        {
            newName = newName[..200].TrimEnd();
        }

        var shortCode = await ViewShortCodeGenerator.GenerateUniqueAsync(_db, ct: ct);
        var nextSortOrder =
            (await _db.DiagramViews
                .Where(v => v.ProjectId == projectId && v.PackageId == targetPackageId)
                .Select(v => (int?)v.SortOrder)
                .MaxAsync(ct) ?? -1) + 1;

        var newViewId = Guid.NewGuid();
        var newView = new DiagramView
        {
            Id = newViewId,
            ProjectId = projectId,
            PackageId = targetPackageId,
            ShortCode = shortCode,
            Name = newName,
            ViewType = sourceView.ViewType,
            ViewpointId = sourceView.ViewpointId,
            Description = sourceView.Description,
            Status = ViewStatuses.Draft,
            IsLocked = false,
            UpdatedAt = DateTime.UtcNow,
            UpdatedByUserId = CurrentUserId,
            SortOrder = nextSortOrder
        };

        var nodeIdMap = new Dictionary<Guid, Guid>(sourceView.Nodes.Count);
        var clonedNodes = new List<ViewNode>(sourceView.Nodes.Count);
        foreach (var srcNode in sourceView.Nodes)
        {
            var clonedId = Guid.NewGuid();
            nodeIdMap[srcNode.Id] = clonedId;
            clonedNodes.Add(new ViewNode
            {
                Id = clonedId,
                ViewId = newViewId,
                ElementId = srcNode.ElementId,
                ParentNodeId = null, // assigned after insert to guarantee FK order
                X = srcNode.X,
                Y = srcNode.Y,
                Width = srcNode.Width,
                Height = srcNode.Height
            });
        }

        var edgeIdMap = sourceView.Edges.ToDictionary(edge => edge.Id, _ => Guid.NewGuid());
        var clonedEdges = new List<ViewEdge>(sourceView.Edges.Count);
        foreach (var srcEdge in sourceView.Edges)
        {
            clonedEdges.Add(new ViewEdge
            {
                Id = edgeIdMap[srcEdge.Id],
                ViewId = newViewId,
                RelationshipId = srcEdge.RelationshipId,
                SourceNodeId = srcEdge.SourceNodeId is { } sourceNode ? nodeIdMap[sourceNode] : null,
                TargetNodeId = srcEdge.TargetNodeId is { } targetNode ? nodeIdMap[targetNode] : null,
                SourceEdgeId = srcEdge.SourceEdgeId is { } sourceEdge ? edgeIdMap[sourceEdge] : null,
                TargetEdgeId = srcEdge.TargetEdgeId is { } targetEdge ? edgeIdMap[targetEdge] : null,
                SourceHandle = srcEdge.SourceHandle,
                TargetHandle = srcEdge.TargetHandle,
                WaypointsJson = srcEdge.WaypointsJson
            });
        }

        _db.DiagramViews.Add(newView);
        if (clonedNodes.Count > 0)
        {
            _db.ViewNodes.AddRange(clonedNodes);
        }
        await _db.SaveChangesAsync(ct);

        var hasParentLinks = false;
        var clonedNodesById = clonedNodes.ToDictionary(n => n.Id);
        foreach (var srcNode in sourceView.Nodes)
        {
            if (srcNode.ParentNodeId.HasValue &&
                nodeIdMap.TryGetValue(srcNode.ParentNodeId.Value, out var newParentId) &&
                nodeIdMap.TryGetValue(srcNode.Id, out var newNodeId) &&
                clonedNodesById.TryGetValue(newNodeId, out var targetCloned))
            {
                targetCloned.ParentNodeId = newParentId;
                hasParentLinks = true;
            }
        }

        if (hasParentLinks)
        {
            await _db.SaveChangesAsync(ct);
        }

        if (clonedEdges.Count > 0)
        {
            _db.ViewEdges.AddRange(clonedEdges);
            await _db.SaveChangesAsync(ct);
        }

        await tx.CommitAsync(ct);

        newView.Nodes = clonedNodes;
        newView.Edges = clonedEdges;

        var dto = newView.ToDto();
        await _notifier.ViewCreatedAsync(projectId, dto, ct);

        return StatusCode(StatusCodes.Status201Created, dto);
    }

    [HttpDelete("{viewId:guid}")]
    public async Task<IActionResult> DeleteView(Guid projectId, Guid viewId, CancellationToken ct)
    {
        var guard = await CheckViewWritePermissionAsync(projectId, viewId, ct, requirePackageAuthority: true);
        if (guard is not null)
        {
            return guard;
        }

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var clearedDefault = await _db.Projects
            .Where(p => p.Id == projectId && p.DefaultViewId == viewId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.DefaultViewId, (Guid?)null), ct);

        await CommentCleanupHelper.DeleteForTargetsAsync(_db, projectId, CommentTargetTypes.View, [viewId], ct);
        await _db.ViewEdges.Where(e => e.ViewId == viewId).ExecuteDeleteAsync(ct);
        await _db.ViewNodes.Where(n => n.ViewId == viewId).ExecuteDeleteAsync(ct);
        await _db.DiagramViews.Where(v => v.Id == viewId && v.ProjectId == projectId).ExecuteDeleteAsync(ct);

        await tx.CommitAsync(ct);
        await _notifier.ViewDeletedAsync(projectId, viewId, ct);

        if (clearedDefault > 0)
        {
            var proj = await _db.Projects
                .AsNoTracking()
                .Where(p => p.Id == projectId)
                .Select(p => new ProjectUpdatedEventDto(p.Id, p.Name, p.Description, p.DefaultViewId))
                .SingleOrDefaultAsync(ct);
            if (proj is not null)
            {
                await _notifier.ProjectUpdatedAsync(projectId, proj, ct);
            }
        }

        return NoContent();
    }

    [HttpPost("{viewId:guid}/nodes/create-element")]
    public async Task<ActionResult<CreateElementAndNodeResponse>> CreateElementAndNode(
        Guid projectId,
        Guid viewId,
        [FromBody] CreateElementAndNodeRequest request,
        CancellationToken ct)
    {
        var guard = await CheckViewWritePermissionAsync(projectId, viewId, ct);
        if (guard is not null)
        {
            return guard;
        }

        if (string.IsNullOrWhiteSpace(request.Title) && !ElementTypes.IsJunction(request.ElementType))
        {
            return BadRequest(new { message = "Element title is required." });
        }

        if (!ElementTypes.IsValid(request.ElementType))
        {
            return BadRequest(new { message = $"Invalid elementType '{request.ElementType}'." });
        }

        var packageExists = await _db.Packages
            .AsNoTracking()
            .AnyAsync(p => p.Id == request.PackageId && p.ProjectId == projectId, ct);
        if (!packageExists)
        {
            return BadRequest(new { message = "Package not found in this project." });
        }

        if (!await _accessService.CanEditPackageAsync(CurrentAccess, projectId, request.PackageId, ct))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Keine Schreibberechtigung für das Ziel-Package des neuen Elements."
            });
        }

        if (request.Tags is not null && request.Tags.Any(t => string.IsNullOrWhiteSpace(t.Key)))
        {
            return BadRequest(new { message = "All element tags must have a non-empty key." });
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

        if (request.ParentNodeId.HasValue)
        {
            var parentNode = await _db.ViewNodes
                .AsNoTracking()
                .Where(n => n.Id == request.ParentNodeId.Value && n.ViewId == viewId)
                .Select(n => new { n.Id, ParentElementType = n.Element!.ElementType })
                .SingleOrDefaultAsync(ct);

            if (parentNode is null)
            {
                return BadRequest(new { message = "Parent node not found in this view." });
            }

            if (!BpmnRelationshipMatrix.IsValidParentChild(parentNode.ParentElementType, request.ElementType, out var parentError))
            {
                return BadRequest(new { message = parentError });
            }
        }

        var (defaultW, defaultH) = GetDefaultSizeForElementType(request.ElementType);
        var width = request.Width.HasValue && request.Width.Value > 0 ? request.Width.Value : defaultW;
        var height = request.Height.HasValue && request.Height.Value > 0 ? request.Height.Value : defaultH;

        var nextElementSortOrder =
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
            SortOrder = nextElementSortOrder,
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

        var node = new ViewNode
        {
            Id = Guid.NewGuid(),
            ViewId = viewId,
            ElementId = elementId,
            ParentNodeId = request.ParentNodeId,
            X = request.X,
            Y = request.Y,
            Width = width,
            Height = height
        };

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        _db.ModelElements.Add(element);
        await _db.SaveChangesAsync(ct);

        _db.ViewNodes.Add(node);
        await _db.SaveChangesAsync(ct);

        await tx.CommitAsync(ct);

        var elementDto = element.ToDto();
        var nodeDto = node.ToDto();

        await _notifier.ElementCreatedAsync(projectId, elementDto, ct);
        await _notifier.ViewNodeAddedAsync(projectId, nodeDto, ct);

        return StatusCode(StatusCodes.Status201Created, new CreateElementAndNodeResponse(elementDto, nodeDto));
    }

    [HttpPost("{viewId:guid}/nodes")]
    public async Task<ActionResult<AddViewNodeResponse>> AddViewNode(
        Guid projectId,
        Guid viewId,
        [FromBody] AddViewNodeRequest request,
        CancellationToken ct)
    {
        var guard = await CheckViewWritePermissionAsync(projectId, viewId, ct);
        if (guard is not null)
        {
            return guard;
        }

        var elementInfo = await _db.ModelElements
            .AsNoTracking()
            .Where(e => e.Id == request.ElementId && e.ProjectId == projectId)
            .Select(e => new { e.Id, e.ElementType })
            .SingleOrDefaultAsync(ct);
        if (elementInfo is null)
        {
            return BadRequest(new { message = "Element not found in this project." });
        }

        if (request.ParentNodeId.HasValue)
        {
            var parentNode = await _db.ViewNodes
                .AsNoTracking()
                .Where(n => n.Id == request.ParentNodeId.Value && n.ViewId == viewId)
                .Select(n => new { n.Id, ParentElementType = n.Element!.ElementType })
                .SingleOrDefaultAsync(ct);

            if (parentNode is null)
            {
                return BadRequest(new { message = "Parent node not found in this view." });
            }

            if (!BpmnRelationshipMatrix.IsValidParentChild(parentNode.ParentElementType, elementInfo.ElementType, out var parentError))
            {
                return BadRequest(new { message = parentError });
            }
        }

        var (defaultW, defaultH) = GetDefaultSizeForElementType(elementInfo.ElementType);
        var width = request.Width.HasValue && request.Width.Value > 0 ? request.Width.Value : defaultW;
        var height = request.Height.HasValue && request.Height.Value > 0 ? request.Height.Value : defaultH;
        var autoConnect = request.AutoConnectExistingRelationships ?? true;

        var requestedId = request.Id.HasValue && request.Id.Value != Guid.Empty ? request.Id.Value : (Guid?)null;
        if (requestedId.HasValue)
        {
            var idExists = await _db.ViewNodes
                .AsNoTracking()
                .AnyAsync(n => n.Id == requestedId.Value, ct);
            if (idExists)
            {
                return Conflict(new { message = "A view node with this ID already exists." });
            }
        }

        var newNode = new ViewNode
        {
            Id = requestedId ?? Guid.NewGuid(),
            ViewId = viewId,
            ElementId = request.ElementId,
            ParentNodeId = request.ParentNodeId,
            X = request.X,
            Y = request.Y,
            Width = width,
            Height = height
        };

        var addedEdges = new List<ViewEdge>();

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var existingNodes = await _db.ViewNodes
            .AsNoTracking()
            .Where(n => n.ViewId == viewId)
            .ToListAsync(ct);

        _db.ViewNodes.Add(newNode);
        await _db.SaveChangesAsync(ct);

        if (autoConnect)
        {
            var existingElementIds = existingNodes.Select(n => n.ElementId).ToHashSet();
            existingElementIds.Add(request.ElementId);

            var candidateRelationships = await _db.ModelRelationships.ElementToElement()
                .AsNoTracking()
                .Where(r => r.ProjectId == projectId &&
                            ((r.SourceElementId == request.ElementId && existingElementIds.Contains(r.TargetElementId!.Value)) ||
                             (r.TargetElementId == request.ElementId && existingElementIds.Contains(r.SourceElementId!.Value))))
                .ToListAsync(ct);

            if (candidateRelationships.Count > 0)
            {
                var existingEdgeKeys = (await _db.ViewEdges
                    .AsNoTracking()
                    .Where(e => e.ViewId == viewId)
                    .Select(e => new { e.RelationshipId, e.SourceNodeId, e.TargetNodeId })
                    .ToListAsync(ct))
                    .Select(e => (e.RelationshipId, e.SourceNodeId, e.TargetNodeId))
                    .ToHashSet();

                var nodesByElement = existingNodes
                    .GroupBy(n => n.ElementId)
                    .ToDictionary(g => g.Key, g => g.ToList());

                foreach (var rel in candidateRelationships)
                {
                    if (rel.SourceElementId == request.ElementId && rel.TargetElementId == request.ElementId)
                    {
                        var key = (rel.Id, newNode.Id, newNode.Id);
                        if (existingEdgeKeys.Add(key))
                        {
                            addedEdges.Add(new ViewEdge
                            {
                                Id = Guid.NewGuid(),
                                ViewId = viewId,
                                RelationshipId = rel.Id,
                                SourceNodeId = newNode.Id,
                                TargetNodeId = newNode.Id
                            });
                        }
                    }
                    else if (rel.SourceElementId == request.ElementId &&
                             nodesByElement.TryGetValue(rel.TargetElementId!.Value, out var targetNodes))
                    {
                        foreach (var targetNode in targetNodes)
                        {
                            var key = (rel.Id, newNode.Id, targetNode.Id);
                            if (existingEdgeKeys.Add(key))
                            {
                                addedEdges.Add(new ViewEdge
                                {
                                    Id = Guid.NewGuid(),
                                    ViewId = viewId,
                                    RelationshipId = rel.Id,
                                    SourceNodeId = newNode.Id,
                                    TargetNodeId = targetNode.Id
                                });
                            }
                        }
                    }
                    else if (rel.TargetElementId == request.ElementId &&
                             nodesByElement.TryGetValue(rel.SourceElementId!.Value, out var sourceNodes))
                    {
                        foreach (var sourceNode in sourceNodes)
                        {
                            var key = (rel.Id, sourceNode.Id, newNode.Id);
                            if (existingEdgeKeys.Add(key))
                            {
                                addedEdges.Add(new ViewEdge
                                {
                                    Id = Guid.NewGuid(),
                                    ViewId = viewId,
                                    RelationshipId = rel.Id,
                                    SourceNodeId = sourceNode.Id,
                                    TargetNodeId = newNode.Id
                                });
                            }
                        }
                    }
                }

                if (addedEdges.Count > 0)
                {
                    _db.ViewEdges.AddRange(addedEdges);
                    await _db.SaveChangesAsync(ct);
                }
            }
        }

        await tx.CommitAsync(ct);

        var nodeDto = newNode.ToDto();
        var edgeDtos = addedEdges.Select(e => e.ToDto()).ToList();

        await _notifier.ViewNodeAddedAsync(projectId, nodeDto, ct);
        foreach (var edgeDto in edgeDtos)
        {
            await _notifier.ViewEdgeAddedAsync(projectId, edgeDto, ct);
        }

        return StatusCode(StatusCodes.Status201Created, new AddViewNodeResponse(nodeDto, edgeDtos));
    }

    [HttpPatch("{viewId:guid}/nodes/{nodeId:guid}/position")]
    public async Task<ActionResult<ViewNodeDto>> PatchViewNodePosition(
        Guid projectId,
        Guid viewId,
        Guid nodeId,
        [FromBody] PatchViewNodePositionRequest request,
        CancellationToken ct)
    {
        if (request.Width.HasValue && request.Width.Value <= 0)
        {
            return BadRequest(new { message = "Width must be greater than 0." });
        }

        if (request.Height.HasValue && request.Height.Value <= 0)
        {
            return BadRequest(new { message = "Height must be greater than 0." });
        }

        var guard = await CheckViewWritePermissionAsync(projectId, viewId, ct);
        if (guard is not null)
        {
            return guard;
        }

        if (request.ParentNodeIdSpecified && request.ParentNodeId.HasValue)
        {
            if (request.ParentNodeId.Value == nodeId)
            {
                return BadRequest(new { message = "A view node cannot be its own parent." });
            }

            var viewNodes = await _db.ViewNodes
                .AsNoTracking()
                .Where(n => n.ViewId == viewId)
                .Select(n => new { n.Id, n.ParentNodeId, ElementType = n.Element!.ElementType })
                .ToListAsync(ct);

            var nodesById = viewNodes.ToDictionary(n => n.Id);
            if (!nodesById.TryGetValue(nodeId, out var currentNodeInfo))
            {
                return NotFound(new { message = "View node not found." });
            }

            if (!nodesById.TryGetValue(request.ParentNodeId.Value, out var targetParentInfo))
            {
                return BadRequest(new { message = "Parent node not found in this view." });
            }

            // Cycle detection: walk up from proposed parent to root
            Guid? cursor = targetParentInfo.Id;
            var visited = new HashSet<Guid> { nodeId };
            while (cursor.HasValue)
            {
                if (!visited.Add(cursor.Value))
                {
                    return BadRequest(new { message = "Circular parent-child node hierarchy is not allowed." });
                }

                cursor = nodesById.TryGetValue(cursor.Value, out var parentRec) ? parentRec.ParentNodeId : null;
            }

            if (!BpmnRelationshipMatrix.IsValidParentChild(targetParentInfo.ElementType, currentNodeInfo.ElementType, out var parentError))
            {
                return BadRequest(new { message = parentError });
            }
        }

        // Concurrency isolation: atomic targeted UPDATE strictly on ViewNodes without touching ModelElements.
        var query = _db.ViewNodes.Where(n => n.Id == nodeId && n.ViewId == viewId);
        var affected = await query.ExecuteUpdateAsync(setters =>
        {
            setters.SetProperty(n => n.X, request.X);
            setters.SetProperty(n => n.Y, request.Y);
            if (request.Width.HasValue) setters.SetProperty(n => n.Width, request.Width.Value);
            if (request.Height.HasValue) setters.SetProperty(n => n.Height, request.Height.Value);
            if (request.ParentNodeIdSpecified) setters.SetProperty(n => n.ParentNodeId, request.ParentNodeId);
        }, ct);

        if (affected == 0)
        {
            return NotFound(new { message = "View node not found." });
        }

        var updatedNode = await _db.ViewNodes
            .AsNoTracking()
            .SingleAsync(n => n.Id == nodeId && n.ViewId == viewId, ct);

        var dto = updatedNode.ToDto();
        await _notifier.ViewNodeMovedAsync(projectId, dto, ct);

        return Ok(dto);
    }

    [HttpDelete("{viewId:guid}/nodes/{nodeId:guid}")]
    public async Task<IActionResult> DeleteViewNode(
        Guid projectId,
        Guid viewId,
        Guid nodeId,
        CancellationToken ct)
    {
        var guard = await CheckViewWritePermissionAsync(projectId, viewId, ct);
        if (guard is not null)
        {
            return guard;
        }

        var targetNode = await _db.ViewNodes
            .AsNoTracking()
            .SingleOrDefaultAsync(n => n.Id == nodeId && n.ViewId == viewId, ct);
        if (targetNode is null)
        {
            return NotFound(new { message = "View node not found." });
        }

        // Removes ONLY the ViewNode and its incident ViewEdges; NEVER deletes the semantic ModelElement.
        // Direct child nodes (e.g. tasks inside a removed Pool/Lane) are promoted to the deleted node's parent
        // with their coordinates adjusted so nothing disappears visually.
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await RelationshipRuleService.LockWorkspaceAsync(_db, projectId, ct);

        var childNodes = await _db.ViewNodes
            .Where(n => n.ViewId == viewId && n.ParentNodeId == nodeId)
            .ToListAsync(ct);

        var reparentedDtos = new List<ViewNodeDto>(childNodes.Count);
        if (childNodes.Count > 0)
        {
            foreach (var child in childNodes)
            {
                child.ParentNodeId = targetNode.ParentNodeId;
                child.X += targetNode.X;
                child.Y += targetNode.Y;
            }
            await _db.SaveChangesAsync(ct);
            reparentedDtos.AddRange(childNodes.Select(c => c.ToDto()));
        }

        var incidentEdgeIds = await _db.ViewEdges
            .Where(e => e.ViewId == viewId && (e.SourceNodeId == nodeId || e.TargetNodeId == nodeId))
            .Select(e => e.Id)
            .ToListAsync(ct);

        incidentEdgeIds = await RelationshipCascadeHelper.CollectViewEdgesAsync(_db, viewId, incidentEdgeIds, ct);
        if (incidentEdgeIds.Count > 0)
        {
            await _db.ViewEdges.Where(e => incidentEdgeIds.Contains(e.Id)).ExecuteDeleteAsync(ct);
        }

        await _db.ViewNodes.Where(n => n.Id == nodeId && n.ViewId == viewId).ExecuteDeleteAsync(ct);

        await tx.CommitAsync(ct);

        foreach (var childDto in reparentedDtos)
        {
            await _notifier.ViewNodeMovedAsync(projectId, childDto, ct);
        }

        foreach (var edgeId in incidentEdgeIds)
        {
            await _notifier.ViewEdgeRemovedAsync(projectId, viewId, edgeId, ct);
        }

        await _notifier.ViewNodeRemovedAsync(projectId, viewId, nodeId, ct);

        return NoContent();
    }

    [HttpPost("{viewId:guid}/edges")]
    public async Task<ActionResult<ViewEdgeDto>> AddViewEdge(
        Guid projectId,
        Guid viewId,
        [FromBody] AddViewEdgeRequest request,
        CancellationToken ct)
    {
        var guard = await CheckViewWritePermissionAsync(projectId, viewId, ct);
        if (guard is not null)
        {
            return guard;
        }

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        if (request.SourceEdgeId.HasValue || request.TargetEdgeId.HasValue)
            await RelationshipRuleService.LockWorkspaceAsync(_db, projectId, ct);

        var relationship = await _db.ModelRelationships
            .AsNoTracking()
            .SingleOrDefaultAsync(r => r.Id == request.RelationshipId && r.ProjectId == projectId, ct);
        if (relationship is null)
        {
            return BadRequest(new { message = "Relationship not found in this project." });
        }

        if (!await RelationshipEndpointResolver.MatchesViewEndpointAsync(
                _db, viewId, request.SourceNodeId, request.SourceEdgeId,
                relationship.SourceElementId, relationship.SourceRelationshipId, ct) ||
            !await RelationshipEndpointResolver.MatchesViewEndpointAsync(
                _db, viewId, request.TargetNodeId, request.TargetEdgeId,
                relationship.TargetElementId, relationship.TargetRelationshipId, ct))
        {
            return BadRequest(new { message = "Die Kantenendpunkte müssen in derselben View liegen und den Endpunkten der Beziehung entsprechen." });
        }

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

        var requestedId = request.Id.HasValue && request.Id.Value != Guid.Empty ? request.Id.Value : (Guid?)null;
        if (requestedId.HasValue)
        {
            var idExists = await _db.ViewEdges
                .AsNoTracking()
                .AnyAsync(e => e.Id == requestedId.Value, ct);
            if (idExists)
            {
                return Conflict(new { message = "A view edge with this ID already exists." });
            }
        }

        var edge = new ViewEdge
        {
            Id = requestedId ?? Guid.NewGuid(),
            ViewId = viewId,
            RelationshipId = request.RelationshipId,
            SourceNodeId = request.SourceNodeId,
            TargetNodeId = request.TargetNodeId,
            SourceEdgeId = request.SourceEdgeId,
            TargetEdgeId = request.TargetEdgeId,
            SourceHandle = request.SourceHandle,
            TargetHandle = request.TargetHandle,
            WaypointsJson = DtoMapper.SerializeWaypoints(request.Waypoints)
        };

        _db.ViewEdges.Add(edge);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var dto = edge.ToDto();
        await _notifier.ViewEdgeAddedAsync(projectId, dto, ct);

        return StatusCode(StatusCodes.Status201Created, dto);
    }

    [HttpPatch("{viewId:guid}/edges/{edgeId:guid}")]
    public async Task<ActionResult<ViewEdgeDto>> PatchViewEdge(
        Guid projectId,
        Guid viewId,
        Guid edgeId,
        [FromBody] PatchViewEdgeRequest request,
        CancellationToken ct)
    {
        if (request.SourceHandleSpecified && !EdgeHandles.IsValidOrNull(request.SourceHandle))
        {
            return BadRequest(new { message = $"Invalid sourceHandle '{request.SourceHandle}'. Allowed values: {string.Join(", ", EdgeHandles.Allowed)}." });
        }

        if (request.TargetHandleSpecified && !EdgeHandles.IsValidOrNull(request.TargetHandle))
        {
            return BadRequest(new { message = $"Invalid targetHandle '{request.TargetHandle}'. Allowed values: {string.Join(", ", EdgeHandles.Allowed)}." });
        }

        if (request.WaypointsSpecified && !DtoMapper.AreWaypointsValid(request.Waypoints, out var waypointError))
        {
            return BadRequest(new { message = waypointError });
        }

        var guard = await CheckViewWritePermissionAsync(projectId, viewId, ct);
        if (guard is not null)
        {
            return guard;
        }

        var edge = await _db.ViewEdges
            .SingleOrDefaultAsync(e => e.Id == edgeId && e.ViewId == viewId, ct);
        if (edge is null)
        {
            return NotFound(new { message = "View edge not found." });
        }

        if ((edge.SourceEdgeId.HasValue && request.SourceHandleSpecified && request.SourceHandle is not null) ||
            (edge.TargetEdgeId.HasValue && request.TargetHandleSpecified && request.TargetHandle is not null))
        {
            return BadRequest(new { message = "Ein Kantenendpunkt auf einer anderen Kante hat keinen Anschlusspunkt am Knoten." });
        }

        if (request.SourceHandleSpecified)
        {
            edge.SourceHandle = request.SourceHandle;
        }

        if (request.TargetHandleSpecified)
        {
            edge.TargetHandle = request.TargetHandle;
        }

        if (request.WaypointsSpecified)
        {
            edge.WaypointsJson = DtoMapper.SerializeWaypoints(request.Waypoints);
        }

        await _db.SaveChangesAsync(ct);

        var dto = edge.ToDto();
        await _notifier.ViewEdgeUpdatedAsync(projectId, dto, ct);

        return Ok(dto);
    }

    [HttpDelete("{viewId:guid}/edges/{edgeId:guid}")]
    public async Task<IActionResult> DeleteViewEdge(
        Guid projectId,
        Guid viewId,
        Guid edgeId,
        CancellationToken ct)
    {
        var guard = await CheckViewWritePermissionAsync(projectId, viewId, ct);
        if (guard is not null)
        {
            return guard;
        }

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await RelationshipRuleService.LockWorkspaceAsync(_db, projectId, ct);
        var edgeIds = await RelationshipCascadeHelper.CollectViewEdgesAsync(_db, viewId, [edgeId], ct);
        var affected = await _db.ViewEdges
            .Where(e => e.Id == edgeId && e.ViewId == viewId)
            .ExecuteDeleteAsync(ct);

        if (affected == 0)
        {
            return NotFound(new { message = "View edge not found." });
        }

        await tx.CommitAsync(ct);
        foreach (var id in edgeIds.AsEnumerable().Reverse())
            await _notifier.ViewEdgeRemovedAsync(projectId, viewId, id, ct);

        return NoContent();
    }

    [HttpPut("{viewId:guid}/layout")]
    public async Task<ActionResult<DiagramViewDto>> BatchUpdateViewLayout(
        Guid projectId,
        Guid viewId,
        [FromBody] BatchUpdateViewLayoutRequest request,
        CancellationToken ct)
    {
        var guard = await CheckViewWritePermissionAsync(projectId, viewId, ct);
        if (guard is not null)
        {
            return guard;
        }

        var view = await _db.DiagramViews
            .AsSplitQuery()
            .Include(v => v.Nodes)
            .Include(v => v.Edges)
            .Include(v => v.UpdatedByUser)
            .Include(v => v.OwnerUser)
            .SingleOrDefaultAsync(v => v.Id == viewId && v.ProjectId == projectId, ct);

        if (view is null)
        {
            return NotFound(new { message = "View not found." });
        }

        var nodesById = view.Nodes.ToDictionary(n => n.Id);
        var edgesById = view.Edges.ToDictionary(e => e.Id);

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        foreach (var item in request.Nodes ?? [])
        {
            if (!nodesById.TryGetValue(item.NodeId, out var node)) continue;
            if (!double.IsFinite(item.X) || !double.IsFinite(item.Y)) continue;

            node.X = Math.Round(item.X);
            node.Y = Math.Round(item.Y);
            if (item.Width.HasValue && double.IsFinite(item.Width.Value) && item.Width.Value > 0)
            {
                node.Width = Math.Round(item.Width.Value);
            }
            if (item.Height.HasValue && double.IsFinite(item.Height.Value) && item.Height.Value > 0)
            {
                node.Height = Math.Round(item.Height.Value);
            }
        }

        foreach (var edgeItem in request.Edges ?? [])
        {
            if (!edgesById.TryGetValue(edgeItem.EdgeId, out var edge)) continue;
            if (!edge.SourceEdgeId.HasValue && EdgeHandles.IsValidOrNull(edgeItem.SourceHandle))
            {
                edge.SourceHandle = edgeItem.SourceHandle;
            }
            if (!edge.TargetEdgeId.HasValue && EdgeHandles.IsValidOrNull(edgeItem.TargetHandle))
            {
                edge.TargetHandle = edgeItem.TargetHandle;
            }
            if (edgeItem.Waypoints is not null && DtoMapper.AreWaypointsValid(edgeItem.Waypoints, out _))
            {
                edge.WaypointsJson = DtoMapper.SerializeWaypoints(edgeItem.Waypoints);
            }
        }

        view.UpdatedAt = DateTime.UtcNow;
        view.UpdatedByUserId = CurrentUserId;

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        if (view.UpdatedByUserId.HasValue)
        {
            await _db.Entry(view).Reference(v => v.UpdatedByUser).LoadAsync(ct);
        }

        var dto = view.ToDto();
        await _notifier.ViewUpdatedAsync(projectId, dto, ct);

        return Ok(dto);
    }
}
