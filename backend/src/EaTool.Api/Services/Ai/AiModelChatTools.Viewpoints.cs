using System.ComponentModel;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services.Ai;

public sealed partial class AiModelChatTools
{
    private const string ListViewpointsDescription = "Listet die 25 Beispiel-Viewpoints und die eigenen Viewpoints des Mandanten mit Zielgruppe, Anliegen und vorgesehenen Typen. Die Nutzungszahl bezieht sich auf den aktuellen Workspace.";

    private async Task<IReadOnlyList<ViewpointDto>> GetWorkspaceViewpointsAsync(CancellationToken ct)
    {
        var service = new ViewpointService(_db);
        return await service.ListAsync(await service.GetTenantIdAsync(_projectId, ct), false, ct);
    }

    private async Task<object> ListViewpointsAsync(
        [Description("Element- und Beziehungstypen mitliefern.")] bool includeTypes = true,
        [Description("Optionale Kategorie: Basic, Motivation, Strategy, ImplementationMigration oder Custom.")] string? category = null,
        CancellationToken ct = default)
    {
        var definitions = await GetWorkspaceViewpointsAsync(ct);
        var counts = await _db.DiagramViews.AsNoTracking()
            .Where(v => v.ProjectId == _projectId && v.ViewpointId != null)
            .GroupBy(v => v.ViewpointId!.Value)
            .Select(g => new { Id = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Id, x => x.Count, ct);

        RecordCall("list_viewpoints", "read", "Viewpoints geladen", true);
        return new
        {
            viewpoints = definitions
                .Where(v => string.IsNullOrWhiteSpace(category) || v.Category.Equals(category.Trim(), StringComparison.OrdinalIgnoreCase))
                .Select(v => new
                {
                    v.Id, v.Name, v.IsBuiltIn, v.Section, v.Category, v.Stakeholders, v.Concerns,
                    v.Purposes, v.Contents,
                    elementTypes = includeTypes ? v.ElementTypes : null,
                    relationshipTypes = includeTypes ? v.RelationshipTypes : null,
                    viewCount = counts.GetValueOrDefault(v.Id),
                }),
        };
    }

    private async Task<ViewpointDto?> FindViewpointAsync(Guid? id, CancellationToken ct) =>
        id.HasValue ? (await GetWorkspaceViewpointsAsync(ct)).FirstOrDefault(v => v.Id == id) : null;

    private async Task<(ViewpointDto? Viewpoint, string? Error)> ResolveViewpointInputAsync(
        string input, string viewType, CancellationToken ct)
    {
        var value = input.Trim();
        if (string.Equals(value, "CLEAR", StringComparison.OrdinalIgnoreCase)) return (null, null);
        if (!ViewTypes.IsArchiMate(viewType)) return (null, "Viewpoints sind nur für ArchiMate-Views verfügbar.");

        Guid? id = Guid.TryParse(value, out var parsed) ? parsed : ArchiMateExampleViewpoints.FindByName(value)?.Id;
        var definitions = await GetWorkspaceViewpointsAsync(ct);
        var definition = definitions.FirstOrDefault(v => id.HasValue ? v.Id == id :
            v.Name.Equals(value, StringComparison.OrdinalIgnoreCase));
        return definition is not null
            ? (definition, null) : (null, "Der Viewpoint wurde in diesem Mandanten nicht gefunden.");
    }

    private static IReadOnlyList<string> DescribeViewpointDeviations(
        ViewpointDto? definition, IEnumerable<(string Title, string Type)> elements, IEnumerable<string> relationships)
    {
        if (definition is null) return [];

        return elements.Distinct().Where(e => !definition.ElementTypes.Contains(e.Type))
            .Select(e => $"„{e.Title}“ ({e.Type}) ist im Viewpoint „{definition.Name}“ nicht vorgesehen.")
            .Concat(relationships.Distinct().Where(t => !definition.RelationshipTypes.Contains(t))
                .Select(t => $"Der Beziehungstyp {t} ist im Viewpoint „{definition.Name}“ nicht vorgesehen."))
            .ToList();
    }
}
