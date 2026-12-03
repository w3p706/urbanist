using EaTool.Api.Domain;

namespace EaTool.Api.Contracts;

public sealed record UserTeamMembershipDto(
    Guid TeamId,
    string TeamName,
    string Role);

public sealed record UserDto(
    Guid Id,
    string Email,
    string DisplayName,
    bool IsSuperAdmin,
    IReadOnlyList<UserTeamMembershipDto> Memberships,
    string AiAudience = AiAudiences.Default);

public sealed record UpdateMyPreferencesRequest(string AiAudience);

public sealed record AuthResponse(
    string Token,
    UserDto User,
    string? RefreshToken = null);

public sealed record RefreshTokenRequest(
    string RefreshToken);

public sealed record LogoutRequest(
    string? RefreshToken = null);

public sealed record LoginRequest(
    string Email,
    string Password);

public sealed record InvitationPreviewDto(
    string Email,
    Guid TeamId,
    string TeamName,
    string Role,
    DateTime ExpiresAt,
    bool UserAlreadyExists);

public sealed record AcceptInvitationRequest(
    string Token,
    string? DisplayName = null,
    string? Password = null);

public sealed record ForgotPasswordRequest(
    string Email);

public sealed record ResetPasswordPreviewDto(
    string Email,
    string DisplayName,
    DateTime ExpiresAt);

public sealed record ResetPasswordRequest(
    string Token,
    string NewPassword);

public sealed record HubTicketResponse(
    string Ticket,
    DateTime ExpiresAtUtc);

public sealed record InspectTokenRequest(
    string Token);
