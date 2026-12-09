namespace EaTool.Api.Domain;

public sealed record JunctionGraphRelationship(Guid Id, Guid SourceId, Guid TargetId, string RelationshipType)
{
    public static JunctionGraphRelationship From(ModelRelationship relationship) =>
        new(relationship.Id, relationship.SourceElementId!.Value, relationship.TargetElementId!.Value, relationship.RelationshipType);
}

public sealed record JunctionRuleViolation(string Code, Guid JunctionId, IReadOnlyList<Guid> RelationshipIds, string Message);

public sealed record JunctionRuleResult(
    IReadOnlyList<JunctionRuleViolation> Errors,
    IReadOnlySet<Guid> IncompleteJunctionIds);

public static class ArchiMateJunctionRules
{
    public static readonly IReadOnlySet<string> ChainRelationshipTypes = new HashSet<string>
    {
        RelationshipTypes.Access, RelationshipTypes.Assignment, RelationshipTypes.Association,
        RelationshipTypes.Flow, RelationshipTypes.Influence, RelationshipTypes.Realization,
        RelationshipTypes.Serving, RelationshipTypes.Triggering
    };

    public static bool IsContainment(string sourceType, string targetType, string relationshipType) =>
        ElementTypes.IsJunction(targetType) &&
        sourceType is ElementTypes.ArchiMatePlateau or ElementTypes.ArchiMateGrouping or ElementTypes.ArchiMateLocation &&
        relationshipType is RelationshipTypes.Aggregation or RelationshipTypes.Composition;

    public static JunctionRuleResult Validate(
        IReadOnlyDictionary<Guid, string> elementTypes,
        IEnumerable<JunctionGraphRelationship> relationships,
        IReadOnlySet<Guid>? focus = null)
    {
        var junctions = elementTypes.Where(entry => ElementTypes.IsJunction(entry.Value)).Select(entry => entry.Key).ToHashSet();
        var errors = new List<JunctionRuleViolation>();
        var incomplete = new HashSet<Guid>();
        if (junctions.Count == 0) return new(errors, incomplete);

        var attached = relationships.Where(edge =>
            (junctions.Contains(edge.SourceId) || junctions.Contains(edge.TargetId)) &&
            elementTypes.ContainsKey(edge.SourceId) && elementTypes.ContainsKey(edge.TargetId)).ToList();
        var chain = attached.Where(edge => !IsContainment(elementTypes[edge.SourceId],
            elementTypes[edge.TargetId], edge.RelationshipType)).ToList();
        var incoming = chain.ToLookup(edge => edge.TargetId);
        var outgoing = chain.ToLookup(edge => edge.SourceId);
        var visited = new HashSet<Guid>();

        foreach (var root in junctions)
        {
            if (!visited.Add(root)) continue;

            var component = new List<Guid> { root };
            var edges = new HashSet<JunctionGraphRelationship>();
            for (var i = 0; i < component.Count; i++)
            {
                var junction = component[i];
                foreach (var edge in incoming[junction].Concat(outgoing[junction]))
                {
                    edges.Add(edge);
                    var other = edge.SourceId == junction ? edge.TargetId : edge.SourceId;
                    if (junctions.Contains(other) && visited.Add(other)) component.Add(other);
                }
            }

            foreach (var junction in component)
            {
                if (!incoming.Contains(junction) || !outgoing.Contains(junction)) incomplete.Add(junction);
            }

            if (focus is not null && !edges.Any(edge => focus.Contains(edge.Id))) continue;

            foreach (var edge in edges)
            {
                if (!ArchiMateRelationshipMatrix.IsRelationshipAllowed(
                        elementTypes[edge.SourceId], elementTypes[edge.TargetId], edge.RelationshipType))
                {
                    errors.Add(new("JUNCTION_HOP_NOT_ALLOWED", root, [edge.Id],
                        $"ArchiMate erlaubt diese {edge.RelationshipType}-Beziehung am Konnektor nicht."));
                }
            }

            var types = edges.Select(edge => edge.RelationshipType).Distinct().ToList();
            if (types.Count > 1)
            {
                errors.Add(new("JUNCTION_MIXED_RELATIONSHIP_TYPES", root, edges.Select(edge => edge.Id).ToList(),
                    $"Ein Konnektor verbindet nur Beziehungen desselben Typs. Hier sind {string.Join(", ", types)} verbunden."));
                continue;
            }

            foreach (var source in edges.Where(edge => !junctions.Contains(edge.SourceId)).GroupBy(edge => edge.SourceId))
            {
                var reached = new HashSet<Guid>();
                var queue = new Queue<(Guid Node, Guid[] Path)>();
                foreach (var edge in source)
                {
                    if (reached.Add(edge.TargetId)) queue.Enqueue((edge.TargetId, [edge.Id]));
                }

                while (queue.TryDequeue(out var step))
                {
                    foreach (var edge in outgoing[step.Node])
                    {
                        if (!reached.Add(edge.TargetId)) continue;
                        Guid[] path = [.. step.Path, edge.Id];
                        if (junctions.Contains(edge.TargetId))
                        {
                            queue.Enqueue((edge.TargetId, path));
                        }
                        else if (!ArchiMateRelationshipMatrix.IsRelationshipAllowed(
                                     elementTypes[source.Key], elementTypes[edge.TargetId], edge.RelationshipType))
                        {
                            errors.Add(new("JUNCTION_PATH_NOT_ALLOWED", root, path,
                                $"ArchiMate erlaubt keine direkte {edge.RelationshipType}-Beziehung von {elementTypes[source.Key]} zu {elementTypes[edge.TargetId]} über den Konnektor."));
                        }
                    }
                }
            }
        }

        return new(errors, incomplete);
    }
}
