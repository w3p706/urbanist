using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Services.Governance;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services.Ai;

/// <summary>
/// Turns persisted card references into live cards (score, traffic light, defects, review, permissions).
/// RBAC is checked on every load; without access the card is returned as unavailable without any data.
/// </summary>
public sealed class AiChatCardResolver
{
    private readonly EaToolDbContext _db;
    private readonly ProjectAccessService _accessService;
    private readonly EntityQualityService _quality;

    public AiChatCardResolver(EaToolDbContext db, ProjectAccessService accessService, EntityQualityService quality)
    {
        _db = db;
        _accessService = accessService;
        _quality = quality;
    }

    /// <summary>Resolves the references; the result has the same order and length as <paramref name="refs"/>.</summary>
    public async Task<IReadOnlyList<AiChatEntityCardDto>> ResolveAsync(
        Guid userId,
        IReadOnlyList<AiChatCardRefDto> refs,
        CancellationToken ct)
    {
        if (refs.Count == 0)
        {
            return Array.Empty<AiChatEntityCardDto>();
        }

        var byProject = new Dictionary<Guid, ProjectContext?>();
        foreach (var projectId in refs.Select(r => r.ProjectId).Distinct())
        {
            byProject[projectId] = await LoadProjectAsync(userId, projectId, ct);
        }

        var result = new List<AiChatEntityCardDto>(refs.Count);
        foreach (var r in refs)
        {
            var ctx = byProject[r.ProjectId];
            if (ctx is null)
            {
                result.Add(new AiChatEntityCardDto(r.ProjectId, r.EntityKind, r.EntityId, r.Reason, string.Empty, null, Unavailable: true));
                continue;
            }

            var item = ctx.Items.FirstOrDefault(i => i.EntityId == r.EntityId &&
                                                     string.Equals(i.EntityKind, r.EntityKind, StringComparison.Ordinal));
            if (item is not null)
            {
                result.Add(new AiChatEntityCardDto(r.ProjectId, r.EntityKind, r.EntityId, r.Reason, ctx.Name, item with { ProjectName = ctx.Name }, Unavailable: false));
                continue;
            }

            var minimal = await BuildMinimalAsync(r, ctx, ct);
            result.Add(minimal is null
                ? new AiChatEntityCardDto(r.ProjectId, r.EntityKind, r.EntityId, r.Reason, ctx.Name, null, Unavailable: true)
                : new AiChatEntityCardDto(r.ProjectId, r.EntityKind, r.EntityId, r.Reason, ctx.Name, minimal, Unavailable: false, Minimal: true));
        }

        return result;
    }

    private sealed record ProjectContext(
        string Name,
        IReadOnlyList<OwnedEntityItemDto> Items,
        Dictionary<Guid, string> PackagePaths);

    private async Task<ProjectContext?> LoadProjectAsync(Guid userId, Guid projectId, CancellationToken ct)
    {
        var access = await _accessService.GetProjectAccessAsync(userId, projectId, ct);
        if (!access.CanRead)
        {
            return null;
        }

        var name = await _db.Projects.AsNoTracking()
            .Where(p => p.Id == projectId)
            .Select(p => p.Name)
            .SingleOrDefaultAsync(ct);
        if (name is null)
        {
            return null;
        }

        var (items, _) = await _quality.EvaluateProjectAsync(projectId, access, onlyOwnerUserId: null, ct);
        var paths = await _quality.BuildPackagePathMapAsync(projectId, ct);
        return new ProjectContext(name, items, paths);
    }

    private async Task<OwnedEntityItemDto?> BuildMinimalAsync(AiChatCardRefDto r, ProjectContext ctx, CancellationToken ct)
    {
        if (string.Equals(r.EntityKind, "View", StringComparison.Ordinal))
        {
            var view = await _db.DiagramViews.AsNoTracking()
                .Where(v => v.Id == r.EntityId && v.ProjectId == r.ProjectId)
                .Select(v => new { v.Name, v.ViewType, v.Description })
                .SingleOrDefaultAsync(ct);
            return view is null
                ? null
                : new OwnedEntityItemDto("View", r.EntityId, r.ProjectId, Guid.Empty, string.Empty, view.Name, view.ViewType,
                    "Views", Truncate(view.Description), null, null, 0, QualityLevels.Good, Array.Empty<QualityIssueDto>(),
                    null, null, false, false, ProjectName: ctx.Name);
        }

        var element = await _db.ModelElements.AsNoTracking()
            .Where(e => e.Id == r.EntityId && e.ProjectId == r.ProjectId)
            .Select(e => new { e.Title, e.ElementType, e.PackageId, e.Description })
            .SingleOrDefaultAsync(ct);
        return element is null
            ? null
            : new OwnedEntityItemDto("Element", r.EntityId, r.ProjectId, element.PackageId,
                ctx.PackagePaths.GetValueOrDefault(element.PackageId, string.Empty), element.Title, element.ElementType,
                string.Empty, Truncate(element.Description), null, null, 0, QualityLevels.Good, Array.Empty<QualityIssueDto>(),
                null, null, false, false, ProjectName: ctx.Name);
    }

    private static string Truncate(string? text) =>
        string.IsNullOrEmpty(text) ? string.Empty : (text.Length <= 400 ? text : text[..400]);
}
