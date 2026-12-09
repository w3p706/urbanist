using EaTool.Api.Data;
using EaTool.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services;

public static class RelationshipRuleService
{
    // Serialize graph validation and writes for a workspace across API instances.
    public static async Task LockWorkspaceAsync(EaToolDbContext db, Guid projectId, CancellationToken ct)
    {
        if (db.Database.IsNpgsql() && db.Database.CurrentTransaction is not null)
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({projectId.ToString("D")}, 68432))", ct);
        }
    }

    public static async Task<string?> ValidateElementTypeChangeForRelationshipEndpointsAsync(
        EaToolDbContext db, Guid projectId, Guid elementId, string newType, CancellationToken ct)
    {
        var incident = db.ModelRelationships.AsNoTracking().Where(relationship =>
            relationship.ProjectId == projectId &&
            (relationship.SourceElementId == elementId || relationship.TargetElementId == elementId));

        var connections = await incident
            .Where(relationship => relationship.SourceRelationshipId.HasValue || relationship.TargetRelationshipId.HasValue)
            .ToListAsync(ct);
        foreach (var connection in connections)
        {
            var element = RelationshipEndpointType.ForElement(newType);
            var relationship = RelationshipEndpointType.ForRelationship(isArchiMate: true);
            var allowed = connection.SourceElementId == elementId
                ? ArchiMateRelationshipEndpointRules.GetAllowedRelationships(element, relationship)
                : ArchiMateRelationshipEndpointRules.GetAllowedRelationships(relationship, element);
            if (!allowed.Contains(connection.RelationshipType))
                return "Der neue Elementtyp ist für eine bestehende Verbindung mit einer Beziehung unzulässig.";
        }

        if (!ArchiMateRelationshipMatrix.IsArchiMateElement(newType))
        {
            var incidentIds = incident.Select(relationship => relationship.Id);
            if (await db.ModelRelationships.AnyAsync(relationship => relationship.ProjectId == projectId &&
                ((relationship.SourceRelationshipId.HasValue && incidentIds.Contains(relationship.SourceRelationshipId.Value)) ||
                 (relationship.TargetRelationshipId.HasValue && incidentIds.Contains(relationship.TargetRelationshipId.Value))), ct))
            {
                return "Der Elementtyp muss zu ArchiMate gehören, solange eine seiner Beziehungen als Endpunkt verwendet wird.";
            }
        }
        return null;
    }

    public static async Task<JunctionRuleResult> ValidateJunctionChangesAsync(
        EaToolDbContext db,
        Guid projectId,
        IReadOnlyCollection<JunctionGraphRelationship> upserts,
        IReadOnlyDictionary<Guid, string>? elementOverrides,
        CancellationToken ct)
    {
        if (upserts.Count == 0 && elementOverrides is null) return new([], new HashSet<Guid>());
        await LockWorkspaceAsync(db, projectId, ct);

        var workspaceElements = db.ModelElements.AsNoTracking().Where(element => element.ProjectId == projectId);
        var junctionIds = (await workspaceElements
            .Where(element => element.ElementType == ElementTypes.ArchiMateAndJunction ||
                              element.ElementType == ElementTypes.ArchiMateOrJunction)
            .Select(element => element.Id).ToListAsync(ct)).ToHashSet();

        if (elementOverrides is not null)
        {
            junctionIds.UnionWith(elementOverrides.Where(entry => ElementTypes.IsJunction(entry.Value)).Select(entry => entry.Key));
        }
        if (junctionIds.Count == 0) return new([], new HashSet<Guid>());

        var focus = upserts.Select(edge => edge.Id).ToHashSet();
        var existing = await db.ModelRelationships.ElementToElement().AsNoTracking()
            .Where(edge => edge.ProjectId == projectId &&
                (junctionIds.Contains(edge.SourceElementId!.Value) || junctionIds.Contains(edge.TargetElementId!.Value)))
            .Select(edge => new JunctionGraphRelationship(edge.Id, edge.SourceElementId!.Value, edge.TargetElementId!.Value, edge.RelationshipType))
            .ToListAsync(ct);
        var graph = existing.Where(edge => !focus.Contains(edge.Id)).Concat(upserts).ToList();
        var endpointIds = graph.SelectMany(edge => new[] { edge.SourceId, edge.TargetId }).ToHashSet();
        var types = await workspaceElements.Where(element => endpointIds.Contains(element.Id))
            .ToDictionaryAsync(element => element.Id, element => element.ElementType, ct);
        if (elementOverrides is not null)
        {
            foreach (var (id, type) in elementOverrides) types[id] = type;
        }
        return ArchiMateJunctionRules.Validate(types, graph, focus);
    }
}
