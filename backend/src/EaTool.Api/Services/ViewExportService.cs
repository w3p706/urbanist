using System.Globalization;
using System.Text;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services;

public sealed record ViewExportResult(
    string FileName,
    byte[] JsonBytes,
    ViewImportPayload Payload);

public sealed class ViewExportService
{
    private readonly EaToolDbContext _db;
    private readonly TimeProvider _timeProvider;

    public ViewExportService(EaToolDbContext db, TimeProvider timeProvider)
    {
        _db = db;
        _timeProvider = timeProvider;
    }

    public async Task<ViewExportResult?> ExportAsync(Guid projectId, Guid viewId, CancellationToken ct = default)
    {
        var project = await _db.Projects
            .AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == projectId, ct);

        if (project is null)
        {
            return null;
        }

        var view = await _db.DiagramViews
            .AsNoTracking()
            .AsSplitQuery()
            .Include(v => v.Nodes)
            .Include(v => v.Edges)
            .Include(v => v.OwnerUser)
            .SingleOrDefaultAsync(v => v.Id == viewId && v.ProjectId == projectId, ct);

        if (view is null)
        {
            return null;
        }

        var placedElementIds = view.Nodes
            .Select(n => n.ElementId)
            .Distinct()
            .ToHashSet();

        var drawnRelationshipIds = view.Edges
            .Select(e => e.RelationshipId)
            .Distinct()
            .ToHashSet();

        var elements = placedElementIds.Count == 0
            ? new List<ModelElement>()
            : await _db.ModelElements
                .AsNoTracking()
                .Include(e => e.Tags)
                .Include(e => e.OwnerUser)
                .Include(e => e.DataSystemOfRecordElement)
                .Where(e => e.ProjectId == projectId && placedElementIds.Contains(e.Id))
                .OrderBy(e => e.SortOrder)
                .ThenBy(e => e.Title)
                .ThenBy(e => e.Id)
                .ToListAsync(ct);

        var relationships = drawnRelationshipIds.Count == 0
            ? new List<ModelRelationship>()
            : await _db.ModelRelationships
                .AsNoTracking()
                .Include(r => r.ExchangedObjects)
                .ThenInclude(eo => eo.Element)
                .Where(r => r.ProjectId == projectId && drawnRelationshipIds.Contains(r.Id))
                .OrderBy(r => r.Id)
                .ToListAsync(ct);

        var definition = view.ViewpointId is { } id && !ArchiMateExampleViewpoints.ById.ContainsKey(id)
            ? await _db.Viewpoints.AsNoTracking().SingleOrDefaultAsync(v => v.TenantId == project.TenantId && v.Id == id, ct)
            : null;

        var payload = new ViewImportPayload
        {
            Format = "ea-view-v1",
            SchemaVersion = "1.0",
            Metadata = new ViewImportMetadata
            {
                SourceSystem = "Urbanist",
                ExportedAt = _timeProvider.GetUtcNow().UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                SourceWorkspaceName = project.Name,
                Description = string.IsNullOrWhiteSpace(view.Description)
                    ? view.Name
                    : $"{view.Name} – {view.Description}"
            },
            View = new ViewImportView
            {
                Id = view.Id,
                Name = view.Name,
                ViewType = view.ViewType,
                ViewpointId = definition is not null ||
                    view.ViewpointId is { } builtInId && ArchiMateExampleViewpoints.ById.ContainsKey(builtInId)
                    ? view.ViewpointId : null,
                Viewpoint = definition is not null ? ViewpointService.ToExport(definition) : null,
                Description = view.Description ?? string.Empty,
                Status = string.IsNullOrWhiteSpace(view.Status) ? ViewStatuses.Draft : view.Status,
                IsLocked = view.IsLocked ? true : null,
                Owner = view.OwnerUserId.HasValue && !string.IsNullOrWhiteSpace(view.OwnerUser?.DisplayName)
                    ? view.OwnerUser.DisplayName
                    : null,
                Nodes = ModelExportMapper.MapViewNodes(view.Nodes),
                Edges = ModelExportMapper.MapViewEdges(view.Edges)
            },
            Elements = elements
                .Select(el => ModelExportMapper.MapViewElement(
                    el,
                    el.DataSystemOfRecordElementId.HasValue &&
                    placedElementIds.Contains(el.DataSystemOfRecordElementId.Value)))
                .ToList(),
            Relationships = relationships
                .Select(r => ModelExportMapper.MapViewRelationship(r, ResolveExchangedObjects(r)))
                .ToList()
        };

        var json = JsonSerializer.Serialize(payload, ModelExportMapper.SerializerOptions);
        var bytes = Encoding.UTF8.GetBytes(json);
        var fileName = $"{ModelExportService.SanitizeFileName(view.Name, "view")}.view.v1.json";

        return new ViewExportResult(fileName, bytes, payload);
    }

    private static IReadOnlyList<ExternalEntityRefDto>? ResolveExchangedObjects(ModelRelationship relationship)
    {
        if (!string.Equals(relationship.RelationshipType, RelationshipTypes.Flow, StringComparison.Ordinal) ||
            relationship.ExchangedObjects.Count == 0)
        {
            return null;
        }

        var list = relationship.ExchangedObjects
            .Where(eo => eo.Element is not null && DataGovernanceElementTypes.IsSupported(eo.Element.ElementType))
            .OrderBy(eo => eo.SortOrder)
            .ThenBy(eo => eo.ElementId)
            .Select(eo => new ExternalEntityRefDto
            {
                Id = eo.Element!.Id,
                ElementType = eo.Element.ElementType,
                Title = eo.Element.Title
            })
            .ToList();

        return list.Count > 0 ? list : null;
    }
}
