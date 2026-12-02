using EaTool.Api.Data;
using EaTool.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services.Email;

/// <summary>Resolves human-readable labels for comment targets (view, element, relationship).</summary>
public static class CommentTargetLabelResolver
{
    public static async Task<Dictionary<(string TargetType, Guid TargetId), string>> ResolveAsync(
        EaToolDbContext _db,
        Guid projectId,
        IEnumerable<ModelComment> comments,
        CancellationToken ct)
    {
        var result = new Dictionary<(string TargetType, Guid TargetId), string>();

        var viewIds = comments
            .Where(c => c.TargetType == CommentTargetTypes.View)
            .Select(c => c.TargetId)
            .Distinct()
            .ToList();
        var elementIds = comments
            .Where(c => c.TargetType == CommentTargetTypes.Element)
            .Select(c => c.TargetId)
            .Distinct()
            .ToList();
        var relIds = comments
            .Where(c => c.TargetType == CommentTargetTypes.Relationship)
            .Select(c => c.TargetId)
            .Distinct()
            .ToList();

        if (viewIds.Count > 0)
        {
            var views = await _db.DiagramViews
                .AsNoTracking()
                .Where(v => v.ProjectId == projectId && viewIds.Contains(v.Id))
                .Select(v => new { v.Id, v.Name })
                .ToListAsync(ct);
            foreach (var v in views)
            {
                result[(CommentTargetTypes.View, v.Id)] = v.Name;
            }
        }

        if (elementIds.Count > 0)
        {
            var elements = await _db.ModelElements
                .AsNoTracking()
                .Where(e => e.ProjectId == projectId && elementIds.Contains(e.Id))
                .Select(e => new { e.Id, e.Title, e.Alias })
                .ToListAsync(ct);
            foreach (var e in elements)
            {
                result[(CommentTargetTypes.Element, e.Id)] = string.IsNullOrWhiteSpace(e.Alias)
                    ? e.Title
                    : $"{e.Title} ({e.Alias})";
            }
        }

        if (relIds.Count > 0)
        {
            var rels = await _db.ModelRelationships
                .AsNoTracking()
                .Where(r => r.ProjectId == projectId && relIds.Contains(r.Id))
                .Select(r => new
                {
                    r.Id,
                    r.RelationshipType,
                    r.Name,
                    SourceTitle = r.SourceElement != null ? r.SourceElement.Title : "?",
                    TargetTitle = r.TargetElement != null ? r.TargetElement.Title : "?"
                })
                .ToListAsync(ct);
            foreach (var r in rels)
            {
                var suffix = string.IsNullOrWhiteSpace(r.Name) ? r.RelationshipType : $"{r.RelationshipType} · {r.Name}";
                result[(CommentTargetTypes.Relationship, r.Id)] = $"{r.SourceTitle} → {r.TargetTitle} ({suffix})";
            }
        }

        return result;
    }
}
