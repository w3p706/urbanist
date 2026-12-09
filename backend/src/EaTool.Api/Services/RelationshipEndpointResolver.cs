using EaTool.Api.Data;
using EaTool.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services;

public sealed record ResolvedRelationshipEndpoint(
    RelationshipEndpointType Type,
    IReadOnlyList<ModelElement> Elements,
    string Label)
{
    public bool CanAuthor(ProjectAccessResult access, IReadOnlyDictionary<Guid, Guid?> packageOwners) =>
        Elements.Any(element => access.CanAuthorRelationshipEndpoint(
            element.CatalogEntryId, packageOwners.GetValueOrDefault(element.PackageId), element.OwnerUserId));
}

public static class RelationshipEndpointResolver
{
    public static async Task<ResolvedRelationshipEndpoint?> ResolveAsync(
        EaToolDbContext db, Guid projectId, Guid? elementId, Guid? relationshipId, CancellationToken ct)
    {
        if (elementId.HasValue == relationshipId.HasValue)
            return null;

        if (elementId.HasValue)
        {
            var element = await db.ModelElements.AsNoTracking()
                .SingleOrDefaultAsync(e => e.ProjectId == projectId && e.Id == elementId, ct);
            return element is null ? null : new(RelationshipEndpointType.ForElement(element.ElementType), [element], element.Title);
        }

        var seen = new HashSet<Guid>();
        var elements = new Dictionary<Guid, ModelElement>();
        var isArchiMate = true;
        var chain = new List<ModelRelationship>();
        while (relationshipId is { } id)
        {
            if (!seen.Add(id) || seen.Count > 16)
                return null;

            var relationship = await db.ModelRelationships.AsNoTracking()
                .Include(r => r.SourceElement).Include(r => r.TargetElement)
                .SingleOrDefaultAsync(r => r.ProjectId == projectId && r.Id == id, ct);
            if (relationship is null)
                return null;

            chain.Add(relationship);
            isArchiMate &= ArchiMateRelationshipMatrix.IsArchiMateRelationshipType(relationship.RelationshipType);
            foreach (var element in new[] { relationship.SourceElement, relationship.TargetElement }.OfType<ModelElement>())
            {
                if (element.ProjectId != projectId)
                    return null;

                elements[element.Id] = element;
                isArchiMate &= ArchiMateRelationshipMatrix.IsArchiMateElement(element.ElementType);
            }
            relationshipId = relationship.SourceRelationshipId ?? relationship.TargetRelationshipId;
        }
        string? label = null;
        for (var index = chain.Count - 1; index >= 0; index--)
        {
            var relationship = chain[index];
            var source = relationship.SourceElement?.Title ?? label ?? "…";
            var target = relationship.TargetElement?.Title ?? label ?? "…";
            label = string.IsNullOrWhiteSpace(relationship.Name)
                ? $"{relationship.RelationshipType} ({source} → {target})"
                : relationship.Name;
        }
        return new(RelationshipEndpointType.ForRelationship(isArchiMate), elements.Values.ToList(), label ?? "Beziehung");
    }

    public static Task<bool> MatchesViewEndpointAsync(
        EaToolDbContext db, Guid viewId, Guid? nodeId, Guid? edgeId,
        Guid? elementId, Guid? relationshipId, CancellationToken ct)
    {
        if (nodeId.HasValue && !edgeId.HasValue && elementId.HasValue && !relationshipId.HasValue)
        {
            return db.ViewNodes.AnyAsync(node =>
                node.Id == nodeId && node.ViewId == viewId && node.ElementId == elementId, ct);
        }

        if (edgeId.HasValue && !nodeId.HasValue && relationshipId.HasValue && !elementId.HasValue)
        {
            return db.ViewEdges.AnyAsync(edge =>
                edge.Id == edgeId && edge.ViewId == viewId && edge.RelationshipId == relationshipId, ct);
        }

        return Task.FromResult(false);
    }
}
