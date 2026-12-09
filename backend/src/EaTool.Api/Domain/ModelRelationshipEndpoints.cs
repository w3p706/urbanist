namespace EaTool.Api.Domain;

public static class ModelRelationshipEndpoints
{
    public static bool IsElementToElement(this ModelRelationship relationship) =>
        relationship.SourceElementId.HasValue && relationship.TargetElementId.HasValue;

    public static IQueryable<ModelRelationship> ElementToElement(this IQueryable<ModelRelationship> relationships) =>
        relationships.Where(relationship => relationship.SourceElementId.HasValue && relationship.TargetElementId.HasValue);
}
