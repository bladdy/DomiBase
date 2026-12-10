using DomiBase.Application.Projects;

namespace DomiBase.Application.Auth.Admin;

/// <summary>
/// Privileged access to the <c>auth</c> schema of a single project. Implemented by the
/// provisioning module with its admin connection string; never registered in the Runtime
/// Plane and never reachable from the public data API. Every value is parametrized and the
/// only identifiers used are the project resource names resolved from trusted metadata.
/// </summary>
public interface IProjectAuthAdmin
{
    Task<AuthUserPage> ListUsersAsync(
        ProjectResourceNames names,
        string? search,
        string? status,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<AuthUserListItem?> FindUserAsync(
        ProjectResourceNames names,
        Guid userId,
        CancellationToken cancellationToken = default);

    /// <summary>Returns the new user id, or <c>null</c> when the email already exists.</summary>
    Task<Guid?> CreateUserAsync(
        ProjectResourceNames names,
        string normalizedEmail,
        string passwordHash,
        string? displayName,
        string? phone,
        bool emailConfirmed,
        IReadOnlyList<Guid> roleIds,
        CancellationToken cancellationToken = default);

    Task<bool> UpdateUserAsync(
        ProjectResourceNames names,
        Guid userId,
        string? displayName,
        string? phone,
        bool? emailConfirmed,
        bool? disabled,
        CancellationToken cancellationToken = default);

    Task<bool> SetPasswordAsync(
        ProjectResourceNames names,
        Guid userId,
        string passwordHash,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteUserAsync(
        ProjectResourceNames names,
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<bool> SetUserRolesAsync(
        ProjectResourceNames names,
        Guid userId,
        IReadOnlyList<Guid> roleIds,
        CancellationToken cancellationToken = default);

    Task<AuthSessionPage> ListSessionsAsync(
        ProjectResourceNames names,
        Guid? userId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<bool> RevokeSessionAsync(
        ProjectResourceNames names,
        Guid sessionId,
        CancellationToken cancellationToken = default);

    Task<int> RevokeUserSessionsAsync(
        ProjectResourceNames names,
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AuthRoleItem>> ListRolesAsync(
        ProjectResourceNames names,
        CancellationToken cancellationToken = default);

    Task<AuthRoleItem?> CreateRoleAsync(
        ProjectResourceNames names,
        string name,
        string? description,
        CancellationToken cancellationToken = default);

    Task<AuthRoleItem?> UpdateRoleAsync(
        ProjectResourceNames names,
        Guid roleId,
        string name,
        string? description,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteRoleAsync(
        ProjectResourceNames names,
        Guid roleId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AuthPermissionItem>> ListPermissionsAsync(
        ProjectResourceNames names,
        CancellationToken cancellationToken = default);

    Task<AuthPermissionItem?> CreatePermissionAsync(
        ProjectResourceNames names,
        string name,
        string resource,
        string action,
        string? description,
        CancellationToken cancellationToken = default);

    Task<bool> DeletePermissionAsync(
        ProjectResourceNames names,
        Guid permissionId,
        CancellationToken cancellationToken = default);

    Task<bool> SetRolePermissionsAsync(
        ProjectResourceNames names,
        Guid roleId,
        IReadOnlyList<Guid> permissionIds,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Guid>> ListRolePermissionIdsAsync(
        ProjectResourceNames names,
        Guid roleId,
        CancellationToken cancellationToken = default);

    Task<AuthSettingsModel> GetSettingsAsync(
        ProjectResourceNames names,
        CancellationToken cancellationToken = default);

    Task<AuthSettingsModel> UpdateSettingsAsync(
        ProjectResourceNames names,
        AuthSettingsUpdate update,
        CancellationToken cancellationToken = default);

    Task<AuthAuditPage> ListAuditAsync(
        ProjectResourceNames names,
        string? action,
        Guid? userId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task WriteAuditAsync(
        ProjectResourceNames names,
        Guid? userId,
        string action,
        string? details,
        CancellationToken cancellationToken = default);
}
