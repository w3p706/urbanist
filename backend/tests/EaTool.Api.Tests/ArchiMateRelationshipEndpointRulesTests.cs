using EaTool.Api.Domain;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class ArchiMateRelationshipEndpointRulesTests
{
    private static readonly RelationshipEndpointType ArchiMateRelationship =
        RelationshipEndpointType.ForRelationship(isArchiMate: true);

    [Theory]
    [InlineData(ElementTypes.ArchiMateGrouping)]
    [InlineData(ElementTypes.ArchiMateLocation)]
    [InlineData(ElementTypes.ArchiMatePlateau)]
    public void CompositeElementsCanAggregateAndComposeRelationshipsInOneDirection(string type)
    {
        var element = RelationshipEndpointType.ForElement(type);

        Assert.Equal(
            [RelationshipTypes.Composition, RelationshipTypes.Aggregation, RelationshipTypes.Association],
            ArchiMateRelationshipEndpointRules.GetAllowedRelationships(element, ArchiMateRelationship));
        Assert.Equal(
            [RelationshipTypes.Association],
            ArchiMateRelationshipEndpointRules.GetAllowedRelationships(ArchiMateRelationship, element));
    }

    [Theory]
    [InlineData(ElementTypes.ArchiMateBusinessProcess)]
    [InlineData(ElementTypes.ArchiMateProduct)]
    public void OtherArchiMateElementsCanOnlyAssociateInEitherDirection(string type)
    {
        var element = RelationshipEndpointType.ForElement(type);

        Assert.Equal(
            [RelationshipTypes.Association],
            ArchiMateRelationshipEndpointRules.GetAllowedRelationships(element, ArchiMateRelationship));
        Assert.Equal(
            [RelationshipTypes.Association],
            ArchiMateRelationshipEndpointRules.GetAllowedRelationships(ArchiMateRelationship, element));
    }

    [Theory]
    [InlineData(ElementTypes.UmlClass)]
    [InlineData(ElementTypes.ArchiMateAndJunction)]
    [InlineData(ElementTypes.ArchiMateOrJunction)]
    public void NonArchiMateElementsAndJunctionsAreExcluded(string type)
    {
        var element = RelationshipEndpointType.ForElement(type);

        Assert.Empty(ArchiMateRelationshipEndpointRules.GetAllowedRelationships(element, ArchiMateRelationship));
        Assert.Empty(ArchiMateRelationshipEndpointRules.GetAllowedRelationships(ArchiMateRelationship, element));
    }

    [Fact]
    public void RejectsTwoRelationshipEndpointsAndNonArchiMateRelationships()
    {
        var process = RelationshipEndpointType.ForElement(ElementTypes.ArchiMateBusinessProcess);
        var nonArchiMateRelationship = RelationshipEndpointType.ForRelationship(isArchiMate: false);

        Assert.Empty(ArchiMateRelationshipEndpointRules.GetAllowedRelationships(ArchiMateRelationship, ArchiMateRelationship));
        Assert.Empty(ArchiMateRelationshipEndpointRules.GetAllowedRelationships(process, nonArchiMateRelationship));
        Assert.Empty(ArchiMateRelationshipEndpointRules.GetAllowedRelationships(nonArchiMateRelationship, process));
    }

    [Theory]
    [InlineData(RelationshipTypes.Association, true, true)]
    [InlineData(RelationshipTypes.Composition, null, true)]
    [InlineData(RelationshipTypes.Composition, true, false)]
    [InlineData(RelationshipTypes.Realization, null, false)]
    public void ValidatesBothEndpointRulesAndRelationshipAttributes(string type, bool? isDirected, bool expected)
    {
        var group = RelationshipEndpointType.ForElement(ElementTypes.ArchiMateGrouping);

        Assert.Equal(expected, ArchiMateRelationshipEndpointRules.ValidateRelationship(
            group, ArchiMateRelationship, type, null, null, isDirected, out var error, out _));
        Assert.Equal(expected, error is null);
    }
}
