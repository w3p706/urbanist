using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services.Analysis;

public sealed partial class ModelAnalysisService
{
    private async Task<IReadOnlyList<LinkedImpactPathDto>> FindLinkedPathsForDirectionAsync(
        ProjectGraphContext start, ModelElement root, Guid reader, string direction, int depth,
        bool influence, bool associations, bool activeOnly, CancellationToken ct)
    {
        if (direction != ImpactAnalysisDirections.Both)
            return await FindLinkedPathsAsync(start, root, reader, direction, depth, influence, associations, activeOnly, ct);

        var downstream = await FindLinkedPathsAsync(start, root, reader, ImpactAnalysisDirections.Downstream, depth,
            influence, associations, activeOnly, ct);
        var upstream = await FindLinkedPathsAsync(start, root, reader, ImpactAnalysisDirections.Upstream, depth,
            influence, associations, activeOnly, ct);
        var seen = downstream.Select(p => p.Steps[^1].ElementId).ToHashSet();
        return [.. downstream, .. upstream.Where(p => seen.Add(p.Steps[^1].ElementId))];
    }

    private async Task<IReadOnlyList<LinkedImpactPathDto>> FindLinkedPathsAsync(
        ProjectGraphContext start, ModelElement root, Guid reader, string direction, int depth,
        bool influence, bool associations, bool activeOnly, CancellationToken ct)
    {
        var tenant = await _db.Projects.Where(p => p.Id == root.ProjectId).Select(p => p.TenantId).SingleAsync(ct);
        var publications = await _db.CatalogEntries.Where(e => e.TenantId == tenant)
            .Select(e => new { e.Id, e.SourceElementId, e.ProjectId }).ToListAsync(ct);
        var bySource = publications.ToDictionary(e => e.SourceElementId);
        var byEntry = publications.ToDictionary(e => e.Id);
        var copies = (await _db.ModelElements.Where(e => e.CatalogTenantId == tenant && e.CatalogEntryId != null)
            .Select(e => new { EntryId = e.CatalogEntryId!.Value, e.ProjectId, e.Id }).ToListAsync(ct)).ToLookup(e => e.EntryId);
        var names = await _db.Projects.Where(p => p.TenantId == tenant).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var permissions = new ProjectAccessService(_db);
        var graphs = new Dictionary<Guid, ProjectGraphContext> { [root.ProjectId] = start };
        var denied = new HashSet<Guid>();
        var edges = new Dictionary<Guid, ILookup<Guid, (Guid From, Guid To, string Type)>>();
        var previous = new Dictionary<Guid, (Guid Parent, LinkedImpactStepDto Step)>();
        var frontier = new Queue<(ModelElement Element, int Hop)>();
        var paths = new List<LinkedImpactPathDto>();

        void Visit(ModelElement element, Guid parent, string? via, int hop)
        {
            var step = new LinkedImpactStepDto(element.ProjectId, names[element.ProjectId], element.Id, element.Title, via);
            if (!previous.TryAdd(element.Id, (parent, step))) return;
            frontier.Enqueue((element, hop));
            if (element.ProjectId == root.ProjectId) return;
            var path = new List<LinkedImpactStepDto>();
            for (var id = element.Id; id != Guid.Empty; id = previous[id].Parent)
                path.Add(previous[id].Step);
            path.Reverse();
            paths.Add(new(path));
        }

        Visit(root, Guid.Empty, null, 0);
        while (frontier.TryDequeue(out var current))
        {
            ct.ThrowIfCancellationRequested();
            if (current.Hop >= depth) continue;
            var element = current.Element;
            var graph = graphs[element.ProjectId];
            if (!edges.TryGetValue(element.ProjectId, out var adjacency))
            {
                var local = new List<(Guid From, Guid To, string Type)>();
                foreach (var rel in graph.Relationships)
                {
                    if (!graph.ElementsById.TryGetValue(rel.SourceElementId!.Value, out var source) ||
                        !graph.ElementsById.TryGetValue(rel.TargetElementId!.Value, out var target)) continue;
                    foreach (var (from, to, _) in GetImpactPropagationDirections(source, target, rel, root.Id, influence, associations))
                        local.Add(direction == ImpactAnalysisDirections.Upstream
                            ? (to, from, rel.RelationshipType) : (from, to, rel.RelationshipType));
                }
                edges[element.ProjectId] = adjacency = local.ToLookup(e => e.From);
            }

            void Follow(ProjectGraphContext destination, Guid id, string via)
            {
                if (!destination.ElementsById.TryGetValue(id, out var next)) return;
                if (activeOnly && destination.AppPortfolioByElementId.TryGetValue(id, out var data) &&
                    IsNonActiveLifecycle(data.LifecycleStatus)) return;
                Visit(next, element.Id, via, current.Hop + 1);
            }

            foreach (var edge in adjacency[element.Id])
            {
                if (element.Id != root.Id && element.ElementType == ElementTypes.ArchiMatePlateau &&
                    edge.Type is RelationshipTypes.Aggregation or RelationshipTypes.Composition) continue;
                Follow(graph, edge.To, edge.Type);
            }

            IEnumerable<(Guid ProjectId, Guid Id)> bridges;
            if (bySource.TryGetValue(element.Id, out var publication))
                bridges = copies[publication.Id].Select(c => (c.ProjectId, c.Id));
            else if (element.CatalogEntryId is Guid entry && byEntry.TryGetValue(entry, out var origin))
                bridges = [(origin.ProjectId, origin.SourceElementId)];
            else continue;

            foreach (var (projectId, id) in bridges)
            {
                if (previous.ContainsKey(id) || denied.Contains(projectId) || !names.ContainsKey(projectId)) continue;
                if (!graphs.TryGetValue(projectId, out var destination))
                {
                    if (!(await permissions.GetProjectAccessAsync(reader, projectId, ct)).CanRead)
                    {
                        denied.Add(projectId);
                        continue;
                    }
                    graphs[projectId] = destination = await LoadProjectGraphContextAsync(projectId, ct);
                }
                Follow(destination, id, "CatalogReference");
            }
        }
        return paths;
    }
}
