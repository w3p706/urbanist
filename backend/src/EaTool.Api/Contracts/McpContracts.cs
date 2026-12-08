namespace EaTool.Api.Contracts;

public sealed record PersonalAccessTokenDto(
    Guid Id,
    string Name,
    string TokenHint,
    IReadOnlyList<string> Scopes,
    IReadOnlyList<string> EffectiveMaxScopes,
    Guid? ScopedProjectId,
    string? ScopedProjectName,
    DateTime CreatedAt,
    DateTime? ExpiresAt,
    DateTime? LastUsedAt,
    DateTime? RevokedAt,
    string Status);

public sealed record PersonalAccessTokensOverviewDto(
    IReadOnlyList<string> AllowedScopes,
    IReadOnlyList<PersonalAccessTokenDto> Tokens);

public sealed record CreatePersonalAccessTokenRequest(
    string Name,
    IReadOnlyList<string> Scopes,
    Guid? ScopedProjectId = null,
    int? ExpiresInDays = 90);

public sealed record CreatePersonalAccessTokenResponse(
    string RawToken,
    PersonalAccessTokenDto Token);

public sealed record AdminPersonalAccessTokenDto(
    Guid Id,
    Guid UserId,
    string UserDisplayName,
    string UserEmail,
    bool UserIsActive,
    string Name,
    string TokenHint,
    IReadOnlyList<string> Scopes,
    Guid? ScopedProjectId,
    string? ScopedProjectName,
    DateTime CreatedAt,
    DateTime? ExpiresAt,
    DateTime? LastUsedAt,
    DateTime? RevokedAt,
    string Status,
    Guid TenantId = default,
    string TenantName = "");

public sealed record McpViewExportSnapshotDto(
    Guid ProjectId,
    string ProjectName,
    DiagramViewDto View,
    IReadOnlyList<ModelRootDto> ModelRoots,
    IReadOnlyList<PackageDto> Packages,
    IReadOnlyList<ModelElementDto> Elements,
    IReadOnlyList<ModelRelationshipDto> Relationships,
    DateTime ExpiresAtUtc);
