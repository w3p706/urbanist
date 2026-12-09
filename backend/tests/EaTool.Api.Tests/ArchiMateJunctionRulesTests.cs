using EaTool.Api.Domain;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class ArchiMateJunctionRulesTests
{
    [Fact]
    public void DirectedPathsCanBranchMergeAndCycleWithoutInventingEndpointPairs()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        var d = Guid.NewGuid();
        var and = Guid.NewGuid();
        var or = Guid.NewGuid();
        var plateau = Guid.NewGuid();
        var types = new Dictionary<Guid, string>
        {
            [a] = ElementTypes.ArchiMateBusinessProcess,
            [b] = ElementTypes.ArchiMateBusinessProcess,
            [c] = ElementTypes.ArchiMateBusinessProcess,
            [d] = ElementTypes.ArchiMateBusinessProcess,
            [and] = ElementTypes.ArchiMateAndJunction,
            [or] = ElementTypes.ArchiMateOrJunction,
            [plateau] = ElementTypes.ArchiMatePlateau,
        };
        var edges = new[] { Edge(a, and), Edge(b, and), Edge(and, or), Edge(or, and), Edge(or, c), Edge(or, d),
            new JunctionGraphRelationship(Guid.NewGuid(), plateau, and, RelationshipTypes.Composition) };

        var result = ArchiMateJunctionRules.Validate(types, edges);

        Assert.Empty(result.Errors);
        Assert.Empty(result.IncompleteJunctionIds);

        var changed = edges[4] with { RelationshipType = RelationshipTypes.Flow };
        result = ArchiMateJunctionRules.Validate(types, [.. edges.Where(edge => edge.Id != changed.Id), changed], new HashSet<Guid> { changed.Id });
        Assert.Contains(result.Errors, error => error.Code == "JUNCTION_MIXED_RELATIONSHIP_TYPES");

        result = ArchiMateJunctionRules.Validate(types, [edges[^1]]);
        Assert.Contains(and, result.IncompleteJunctionIds);
    }

    [Fact]
    public void RejectsAChainWhenHopsAreAllowedButItsDirectedEndpointPairIsForbidden()
    {
        var source = Guid.NewGuid();
        var target = Guid.NewGuid();
        var and = Guid.NewGuid();
        var or = Guid.NewGuid();
        var types = new Dictionary<Guid, string>
        {
            [source] = ElementTypes.ArchiMateBusinessObject,
            [target] = ElementTypes.ArchiMateBusinessProcess,
            [and] = ElementTypes.ArchiMateAndJunction,
            [or] = ElementTypes.ArchiMateOrJunction
        };
        var edges = new[] { Edge(source, and), Edge(and, or), Edge(or, target) };

        Assert.All(edges, edge => Assert.True(ArchiMateRelationshipMatrix.IsRelationshipAllowed(
            types[edge.SourceId], types[edge.TargetId], edge.RelationshipType)));

        var violation = Assert.Single(ArchiMateJunctionRules.Validate(types, edges).Errors);
        Assert.Equal("JUNCTION_PATH_NOT_ALLOWED", violation.Code);
        Assert.Equal(edges.Select(edge => edge.Id), violation.RelationshipIds);
    }

    private static JunctionGraphRelationship Edge(Guid from, Guid to) =>
        new(Guid.NewGuid(), from, to, RelationshipTypes.Triggering);
}
