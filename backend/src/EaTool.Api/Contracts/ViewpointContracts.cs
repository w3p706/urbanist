namespace EaTool.Api.Contracts;

public sealed record ViewpointDto(
    Guid Id,
    string Name,
    string Stakeholders,
    string Concerns,
    string Description,
    IReadOnlyList<string> ElementTypes,
    IReadOnlyList<string> RelationshipTypes,
    bool IsBuiltIn,
    string Category,
    string? Section = null,
    string? Scope = null,
    IReadOnlyList<string>? Purposes = null,
    IReadOnlyList<string>? Contents = null,
    string? SuggestedViewType = null,
    int? ViewCount = null,
    int? WorkspaceCount = null);

public sealed record SaveViewpointRequest(
    string? Name = null,
    string? Stakeholders = null,
    string? Concerns = null,
    string? Description = null,
    IReadOnlyList<string>? ElementTypes = null,
    IReadOnlyList<string>? RelationshipTypes = null,
    IReadOnlyList<string>? Purposes = null,
    IReadOnlyList<string>? Contents = null);
