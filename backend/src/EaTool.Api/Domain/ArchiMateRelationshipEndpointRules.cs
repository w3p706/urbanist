namespace EaTool.Api.Domain;

public readonly record struct RelationshipEndpointType
{
    private RelationshipEndpointType(string? elementType, bool isRelationship, bool isArchiMateRelationship)
    {
        ElementType = elementType;
        IsRelationship = isRelationship;
        IsArchiMateRelationship = isArchiMateRelationship;
    }

    public string? ElementType { get; }
    public bool IsRelationship { get; }
    public bool IsArchiMateRelationship { get; }

    public static RelationshipEndpointType ForElement(string elementType) => new(elementType, false, false);

    public static RelationshipEndpointType ForRelationship(bool isArchiMate) => new(null, true, isArchiMate);
}

public static class ArchiMateRelationshipEndpointRules
{
    private static readonly IReadOnlyList<string> AssociationOnly =
        Array.AsReadOnly(new[] { RelationshipTypes.Association });

    private static readonly IReadOnlyList<string> FromComposite =
        Array.AsReadOnly(new[] { RelationshipTypes.Composition, RelationshipTypes.Aggregation, RelationshipTypes.Association });

    public static IReadOnlyList<string> GetAllowedRelationships(
        RelationshipEndpointType source, RelationshipEndpointType target)
    {
        if (source.ElementType is { } sourceType && target.ElementType is { } targetType)
        {
            return ArchiMateRelationshipMatrix.GetAllowedRelationships(sourceType, targetType);
        }

        if (source.IsRelationship == target.IsRelationship)
        {
            return [];
        }

        var element = source.IsRelationship ? target : source;
        var relationship = source.IsRelationship ? source : target;
        if (!relationship.IsArchiMateRelationship ||
            !ArchiMateRelationshipMatrix.IsArchiMateElement(element.ElementType) ||
            ElementTypes.IsJunction(element.ElementType))
        {
            return [];
        }

        // ArchiMate 3.2, Appendix B.6, Table 21.
        return !source.IsRelationship &&
            element.ElementType is ElementTypes.ArchiMateGrouping or ElementTypes.ArchiMateLocation or ElementTypes.ArchiMatePlateau
            ? FromComposite
            : AssociationOnly;
    }

    public static bool ValidateRelationship(
        RelationshipEndpointType source,
        RelationshipEndpointType target,
        string relationshipType,
        string? accessType,
        string? influenceModifier,
        bool? isDirected,
        out string? error,
        out IReadOnlyList<string>? allowedTypes,
        string? sourceMultiplicity = null,
        string? targetMultiplicity = null,
        string? sourceRole = null,
        string? targetRole = null,
        string? stereotype = null,
        bool? isDefaultFlow = null,
        string? conditionExpression = null,
        string? crudFlags = null,
        bool? isSystemOfRecord = null)
    {
        if (source.ElementType is { } sourceType && target.ElementType is { } targetType)
        {
            return ArchiMateRelationshipMatrix.ValidateRelationship(
                sourceType, targetType, relationshipType, accessType, influenceModifier, isDirected,
                out error, out allowedTypes, sourceMultiplicity, targetMultiplicity,
                sourceRole, targetRole, stereotype, isDefaultFlow, conditionExpression, crudFlags, isSystemOfRecord);
        }

        var permitted = GetAllowedRelationships(source, target);
        allowedTypes = null;
        if (!permitted.Contains(relationshipType))
        {
            allowedTypes = permitted;
            if (source.IsRelationship && target.IsRelationship)
            {
                error = "Zwischen zwei Beziehungen ist keine Beziehung zulässig.";
            }
            else if (permitted.Count == 0)
            {
                error = "Als Gegenüber einer ArchiMate-Beziehung ist ein ArchiMate-Element ohne Konnektorfunktion erforderlich.";
            }
            else
            {
                error = $"Für diese Endpunkte sind folgende Beziehungstypen zulässig: {string.Join(", ", permitted)}.";
            }
            return false;
        }

        return ArchiMateRelationshipMatrix.ValidateRelationshipAttributes(
            relationshipType, accessType, influenceModifier, isDirected, sourceMultiplicity,
            targetMultiplicity, sourceRole, targetRole, stereotype, isDefaultFlow,
            conditionExpression, crudFlags, isSystemOfRecord, out error);
    }
}
