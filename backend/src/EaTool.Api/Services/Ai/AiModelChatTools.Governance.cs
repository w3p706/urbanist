using System.ComponentModel;
using EaTool.Api.Contracts;
using EaTool.Api.Services.Governance;

namespace EaTool.Api.Services.Ai;

public sealed partial class AiModelChatTools
{
    private async Task<object> GetOwnershipQualityOverviewAsync(
        [Description("Filter: 'mine' (nur eigene Entitäten), 'unassigned' (ohne Owner), 'critical' (Ampel kritisch) oder 'all' (Standard).")] string? scope = "all",
        [Description("Optionaler Owner-Filter: UUID, E-Mail oder Anzeigename.")] string? ownerUserId = null,
        [Description("Optionale Kategorie: Applications, Technologies, Capabilities, Processes, Data, Transformation oder Views.")] string? category = null,
        [Description("Maximale Anzahl gelieferter Entitäten (Standard 40, maximal 150).")] int limit = 40,
        CancellationToken ct = default)
    {
        var (access, _) = await ResolveAccessAndOwnersAsync(ct);
        if (!access.CanRead)
        {
            return ToolError("get_ownership_quality_overview", "read", "Kein Lesezugriff auf den Workspace.");
        }

        var quality = new EntityQualityService(
            _db,
            ResolveAccessService(),
            ResolvePortfolioService(),
            new OwnershipService(_db),
            _timeProvider);
        var overview = await quality.GetProjectOverviewAsync(_projectId, access, ct);

        IEnumerable<OwnedEntityItemDto> items = overview.Items;
        switch ((scope ?? "all").Trim().ToLowerInvariant())
        {
            case "mine":
                items = items.Where(i => i.OwnerUserId == _userId);
                break;
            case "unassigned":
                items = items.Where(i => !i.OwnerUserId.HasValue);
                break;
            case "critical":
                items = items.Where(i => i.QualityLevel == QualityLevels.Critical);
                break;
        }

        if (!string.IsNullOrWhiteSpace(ownerUserId))
        {
            var (resolved, _, error) = await ResolveOwnerInputAsync(ownerUserId, ct);
            if (error is not null || !resolved.HasValue)
            {
                return ToolError("get_ownership_quality_overview", "read", error ?? "Owner nicht gefunden.");
            }
            items = items.Where(i => i.OwnerUserId == resolved.Value);
        }

        if (!string.IsNullOrWhiteSpace(category))
        {
            var cat = category.Trim();
            items = items.Where(i => string.Equals(i.Category, cat, StringComparison.OrdinalIgnoreCase));
        }

        var filtered = items.OrderBy(i => i.QualityScore).ToList();
        var page = filtered.Take(Math.Clamp(limit <= 0 ? 40 : limit, 1, 150)).ToList();

        RecordCall(
            "get_ownership_quality_overview",
            "read",
            $"Owner & Qualität: {filtered.Count} Entitäten (Ø {overview.Kpis.AverageQuality} %)",
            true);

        return new
        {
            kpis = overview.Kpis,
            reviewIntervalMonths = overview.ReviewIntervalMonths,
            owners = overview.Owners,
            totalMatched = filtered.Count,
            returned = page.Count,
            entities = page.Select(i => new
            {
                i.EntityKind,
                i.EntityId,
                i.Title,
                i.TypeKey,
                i.Category,
                i.PackagePath,
                i.OwnerUserId,
                i.OwnerDisplayName,
                i.QualityScore,
                i.QualityLevel,
                issues = i.Issues.Select(x => new { x.Code, x.Severity, x.Message }),
                i.LastReviewedAt,
                i.ViewStatus,
                i.CanEdit
            })
        };
    }
}
