using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Data;

public static class RelationshipCascadeHelper
{
    public static Task<List<Guid>> CollectRelationshipsAsync(
        EaToolDbContext db, Guid projectId, IReadOnlyCollection<Guid> roots, CancellationToken ct) =>
        CollectAsync(roots, layer => db.ModelRelationships.AsNoTracking()
            .Where(relationship => relationship.ProjectId == projectId &&
                ((relationship.SourceRelationshipId.HasValue && layer.Contains(relationship.SourceRelationshipId.Value)) ||
                 (relationship.TargetRelationshipId.HasValue && layer.Contains(relationship.TargetRelationshipId.Value))))
            .Select(relationship => relationship.Id).ToListAsync(ct));

    public static Task<List<Guid>> CollectViewEdgesAsync(
        EaToolDbContext db, Guid viewId, IReadOnlyCollection<Guid> roots, CancellationToken ct) =>
        CollectAsync(roots, layer => db.ViewEdges.AsNoTracking()
            .Where(edge => edge.ViewId == viewId &&
                ((edge.SourceEdgeId.HasValue && layer.Contains(edge.SourceEdgeId.Value)) ||
                 (edge.TargetEdgeId.HasValue && layer.Contains(edge.TargetEdgeId.Value))))
            .Select(edge => edge.Id).ToListAsync(ct));

    private static async Task<List<Guid>> CollectAsync(
        IReadOnlyCollection<Guid> roots, Func<List<Guid>, Task<List<Guid>>> findDependents)
    {
        var ids = roots.Distinct().ToList();
        var seen = ids.ToHashSet();
        var layer = ids;
        while (layer.Count > 0)
        {
            layer = (await findDependents(layer)).Where(seen.Add).ToList();
            ids.AddRange(layer);
        }
        return ids;
    }
}
