namespace EaTool.Api.Contracts;

public sealed record AdminTeamDto(
    Guid Id,
    string Name,
    string Description,
    DateTime CreatedAt,
    int MemberCount,
    int ProjectCount,
    int PendingInvitationCount);

public sealed record CreateTeamRequest(
    string Name,
    string? Description = null,
    Guid? TenantId = null);

public sealed record UpdateTeamRequest(
    string? Name = null,
    string? Description = null);

public sealed record AdminTeamMemberDto(
    Guid TeamId,
    Guid UserId,
    string Email,
    string DisplayName,
    bool IsActive,
    string Role,
    DateTime CreatedAt);

public sealed record UpsertTeamMemberRequest(
    string Role);

public sealed record AdminTenantSummaryDto(
    Guid Id,
    string Name,
    bool IsActive,
    int TeamCount,
    int MemberCount,
    int WorkspaceCount,
    int AdminCount);

public sealed record AdminUserTenantDto(
    Guid TenantId,
    string TenantName,
    bool IsTenantAdmin);

public sealed record AdminUserTeamMembershipDto(
    Guid TeamId,
    string TeamName,
    string Role,
    Guid TenantId,
    string TenantName);

public sealed record AdminUserDto(
    Guid Id,
    string Email,
    string DisplayName,
    bool IsSuperAdmin,
    bool IsActive,
    DateTime CreatedAt,
    IReadOnlyList<UserTeamMembershipDto> Memberships,
    IReadOnlyList<AdminUserTenantDto>? Tenants = null,
    IReadOnlyList<AdminUserTeamMembershipDto>? TeamMemberships = null);

public sealed record CreateUserRequest(
    string Email,
    string DisplayName,
    string Password,
    bool IsSuperAdmin = false,
    Guid? InitialTeamId = null,
    string? InitialTeamRole = null);

public sealed record UpdateUserRequest(
    string? DisplayName = null,
    bool? IsSuperAdmin = null,
    bool? IsActive = null,
    string? NewPassword = null);

public sealed record AdminInvitationDto(
    Guid Id,
    Guid TeamId,
    string TeamName,
    string Email,
    string Role,
    DateTime ExpiresAt,
    DateTime? AcceptedAt,
    DateTime? RevokedAt,
    DateTime CreatedAt,
    string Status);

public sealed record CreateInvitationRequest(
    string Email,
    string Role,
    int? ExpiresInDays = null);

// -------------------------------------------------------------------------
// AI Multi-Provider & Model Configuration (Super Admin)
// -------------------------------------------------------------------------

public sealed record DiscoveredAiModelDto(
    string ModelId,
    string DisplayName,
    bool SupportsThinking);

public sealed record AdminAiEnabledModelDto(
    Guid Id,
    string Provider,
    string ModelId,
    string DisplayName,
    bool SupportsThinking,
    bool IsDefault,
    int SortOrder);

public sealed record AdminAiProviderConfigDto(
    string Provider,
    string DisplayName,
    bool HasApiKey,
    string ApiKeyHint,
    bool IsEnabled,
    DateTime? UpdatedAt,
    IReadOnlyList<DiscoveredAiModelDto> AvailableModels,
    IReadOnlyList<AdminAiEnabledModelDto> EnabledModels);

public sealed record UpsertAiProviderRequest(
    string? ApiKey = null,
    bool? IsEnabled = null);

public sealed record EnableAiModelInput(
    string ModelId,
    string? DisplayName = null,
    bool SupportsThinking = false);

public sealed record UpdateAiProviderModelsRequest(
    IReadOnlyList<EnableAiModelInput> Models);

public sealed record SetDefaultAiModelRequest(
    string Provider,
    string ModelId);
