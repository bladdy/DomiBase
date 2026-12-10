namespace DomiBase.Application.Auth.Admin;

/// <summary>Read model of a project end user for the Control Plane panel.</summary>
public sealed record AuthUserListItem(
    Guid Id,
    string Email,
    string? DisplayName,
    string? Phone,
    IReadOnlyList<string> Providers,
    IReadOnlyList<Guid> RoleIds,
    IReadOnlyList<string> RoleNames,
    DateTimeOffset? EmailVerifiedAt,
    DateTimeOffset? LastSignInAt,
    DateTimeOffset? BannedUntil,
    DateTimeOffset? DisabledAt,
    DateTimeOffset CreatedAt);

public sealed record AuthUserPage(IReadOnlyList<AuthUserListItem> Items, int Page, int PageSize, int Total);

public sealed record AuthUserCreate(
    string Email,
    string Password,
    string? DisplayName,
    string? Phone,
    bool EmailConfirmed,
    IReadOnlyList<Guid>? RoleIds);

public sealed record AuthUserUpdate(
    string? DisplayName,
    string? Phone,
    bool? EmailConfirmed,
    bool? Disabled);

public sealed record AuthRoleItem(
    Guid Id,
    string Name,
    string? Description,
    DateTimeOffset CreatedAt,
    int UserCount,
    int PermissionCount);

public sealed record AuthPermissionItem(
    Guid Id,
    string Name,
    string Resource,
    string Action,
    string? Description,
    DateTimeOffset CreatedAt);

public sealed record AuthSessionItem(
    Guid Id,
    Guid UserId,
    string UserEmail,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastUsedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? ConsumedAt,
    DateTimeOffset? RevokedAt,
    string? UserAgent,
    string? Ip);

public sealed record AuthSessionPage(IReadOnlyList<AuthSessionItem> Items, int Page, int PageSize, int Total);

public sealed record AuthSettingsModel(
    bool AllowSignups,
    bool RequireEmailConfirmation,
    int PasswordMinLength,
    int AccessTokenLifetimeMinutes,
    int RefreshTokenLifetimeDays,
    string? SiteUrl,
    IReadOnlyList<string> RedirectUrls,
    DateTimeOffset UpdatedAt);

public sealed record AuthSettingsUpdate(
    bool? AllowSignups,
    bool? RequireEmailConfirmation,
    int? PasswordMinLength,
    int? AccessTokenLifetimeMinutes,
    int? RefreshTokenLifetimeDays,
    string? SiteUrl,
    IReadOnlyList<string>? RedirectUrls);

public sealed record AuthAuditItem(
    Guid Id,
    Guid? UserId,
    string? UserEmail,
    string Action,
    string? Details,
    DateTimeOffset CreatedAt);

public sealed record AuthAuditPage(IReadOnlyList<AuthAuditItem> Items, int Page, int PageSize, int Total);

public sealed record AuthRoleWrite(string Name, string? Description);

public sealed record AuthPermissionWrite(string Name, string Resource, string Action, string? Description);
