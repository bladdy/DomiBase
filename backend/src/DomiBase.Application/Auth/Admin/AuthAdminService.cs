using System.Net.Mail;
using DomiBase.Application.Projects;
using DomiBase.Application.Schema;
using Microsoft.Extensions.Logging;

namespace DomiBase.Application.Auth.Admin;

/// <summary>
/// Control Plane orchestration for the per-project <c>auth</c> schema. Validates input,
/// hashes passwords and records audit events; all SQL lives in
/// <see cref="IProjectAuthAdmin"/> behind the provisioning module.
/// </summary>
public sealed class AuthAdminService(
    ProjectSchemaResolver resolver,
    IProjectAuthAdmin admin,
    IPasswordHasher passwordHasher,
    ILogger<AuthAdminService> logger)
{
    private const int MinPasswordLength = 8;
    private const int MaxPasswordLength = 1024;
    private const int MaxDisplayNameLength = 100;
    private const int MaxPhoneLength = 40;
    private const int MaxPageSize = 100;

    public async Task<ControlResult<AuthUserPage>> ListUsersAsync(
        Guid projectId,
        string? search,
        string? status,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var resolved = await ResolveAsync(projectId, cancellationToken);
        if (!resolved.Succeeded)
        {
            return Fail<AuthUserPage>(resolved);
        }

        var normalizedStatus = status?.Trim().ToLowerInvariant();
        if (normalizedStatus is not (null or "" or "active" or "disabled" or "banned"))
        {
            return ControlResult<AuthUserPage>.Fail(
                ControlErrorCode.Validation,
                "status must be 'active', 'disabled' or 'banned'.");
        }

        var (safePage, safePageSize) = NormalizePagination(page, pageSize);
        var result = await admin.ListUsersAsync(
            resolved.Value!,
            string.IsNullOrWhiteSpace(search) ? null : search.Trim(),
            string.IsNullOrWhiteSpace(normalizedStatus) ? null : normalizedStatus,
            safePage,
            safePageSize,
            cancellationToken);

        return ControlResult<AuthUserPage>.Ok(result);
    }

    public async Task<ControlResult<AuthUserListItem>> GetUserAsync(
        Guid projectId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var resolved = await ResolveAsync(projectId, cancellationToken);
        if (!resolved.Succeeded)
        {
            return Fail<AuthUserListItem>(resolved);
        }

        var user = await admin.FindUserAsync(resolved.Value!, userId, cancellationToken);
        return user is null
            ? ControlResult<AuthUserListItem>.Fail(ControlErrorCode.NotFound, "The user was not found.")
            : ControlResult<AuthUserListItem>.Ok(user);
    }

    public async Task<ControlResult<AuthUserListItem>> CreateUserAsync(
        Guid projectId,
        AuthUserCreate request,
        CancellationToken cancellationToken = default)
    {
        var resolved = await ResolveAsync(projectId, cancellationToken);
        if (!resolved.Succeeded)
        {
            return Fail<AuthUserListItem>(resolved);
        }

        var emailError = ValidateEmail(request.Email);
        if (emailError is not null)
        {
            return ControlResult<AuthUserListItem>.Fail(ControlErrorCode.Validation, emailError);
        }

        var passwordError = ValidatePassword(request.Password);
        if (passwordError is not null)
        {
            return ControlResult<AuthUserListItem>.Fail(ControlErrorCode.Validation, passwordError);
        }

        var displayName = NormalizeOptional(request.DisplayName, MaxDisplayNameLength, "displayName");
        if (displayName.Error is not null)
        {
            return ControlResult<AuthUserListItem>.Fail(ControlErrorCode.Validation, displayName.Error);
        }

        var phone = NormalizeOptional(request.Phone, MaxPhoneLength, "phone");
        if (phone.Error is not null)
        {
            return ControlResult<AuthUserListItem>.Fail(ControlErrorCode.Validation, phone.Error);
        }

        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var passwordHash = passwordHasher.Hash(request.Password);
        var roleIds = request.RoleIds?.Where(id => id != Guid.Empty).Distinct().ToArray() ?? [];

        var userId = await admin.CreateUserAsync(
            resolved.Value!,
            normalizedEmail,
            passwordHash,
            displayName.Value,
            phone.Value,
            request.EmailConfirmed,
            roleIds,
            cancellationToken);

        if (userId is null)
        {
            return ControlResult<AuthUserListItem>.Fail(
                ControlErrorCode.Conflict,
                "A user with this email already exists in the project.");
        }

        var created = await admin.FindUserAsync(resolved.Value!, userId.Value, cancellationToken);
        await AuditAsync(resolved.Value!, userId, "admin.user_created", normalizedEmail, cancellationToken);

        return created is null
            ? ControlResult<AuthUserListItem>.Fail(ControlErrorCode.NotFound, "The created user could not be read back.")
            : ControlResult<AuthUserListItem>.Ok(created);
    }

    public async Task<ControlResult<AuthUserListItem>> UpdateUserAsync(
        Guid projectId,
        Guid userId,
        AuthUserUpdate request,
        CancellationToken cancellationToken = default)
    {
        var resolved = await ResolveAsync(projectId, cancellationToken);
        if (!resolved.Succeeded)
        {
            return Fail<AuthUserListItem>(resolved);
        }

        var displayName = NormalizeOptional(request.DisplayName, MaxDisplayNameLength, "displayName");
        if (displayName.Error is not null)
        {
            return ControlResult<AuthUserListItem>.Fail(ControlErrorCode.Validation, displayName.Error);
        }

        var phone = NormalizeOptional(request.Phone, MaxPhoneLength, "phone");
        if (phone.Error is not null)
        {
            return ControlResult<AuthUserListItem>.Fail(ControlErrorCode.Validation, phone.Error);
        }

        var updated = await admin.UpdateUserAsync(
            resolved.Value!,
            userId,
            displayName.Value,
            phone.Value,
            request.EmailConfirmed,
            request.Disabled,
            cancellationToken);

        if (!updated)
        {
            return ControlResult<AuthUserListItem>.Fail(ControlErrorCode.NotFound, "The user was not found.");
        }

        var item = await admin.FindUserAsync(resolved.Value!, userId, cancellationToken);
        await AuditAsync(
            resolved.Value!,
            userId,
            request.Disabled == true ? "admin.user_disabled" : "admin.user_updated",
            null,
            cancellationToken);

        return item is null
            ? ControlResult<AuthUserListItem>.Fail(ControlErrorCode.NotFound, "The user was not found.")
            : ControlResult<AuthUserListItem>.Ok(item);
    }

    public async Task<ControlResult<bool>> SetPasswordAsync(
        Guid projectId,
        Guid userId,
        string? password,
        CancellationToken cancellationToken = default)
    {
        var resolved = await ResolveAsync(projectId, cancellationToken);
        if (!resolved.Succeeded)
        {
            return Fail<bool>(resolved);
        }

        var passwordError = ValidatePassword(password);
        if (passwordError is not null)
        {
            return ControlResult<bool>.Fail(ControlErrorCode.Validation, passwordError);
        }

        var updated = await admin.SetPasswordAsync(
            resolved.Value!,
            userId,
            passwordHasher.Hash(password!),
            cancellationToken);

        if (!updated)
        {
            return ControlResult<bool>.Fail(ControlErrorCode.NotFound, "The user was not found.");
        }

        await AuditAsync(resolved.Value!, userId, "admin.password_changed", null, cancellationToken);
        return ControlResult<bool>.Ok(true);
    }

    public async Task<ControlResult<bool>> DeleteUserAsync(
        Guid projectId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var resolved = await ResolveAsync(projectId, cancellationToken);
        if (!resolved.Succeeded)
        {
            return Fail<bool>(resolved);
        }

        var deleted = await admin.DeleteUserAsync(resolved.Value!, userId, cancellationToken);
        if (!deleted)
        {
            return ControlResult<bool>.Fail(ControlErrorCode.NotFound, "The user was not found.");
        }

        await AuditAsync(resolved.Value!, null, "admin.user_deleted", userId.ToString(), cancellationToken);
        return ControlResult<bool>.Ok(true);
    }

    public async Task<ControlResult<bool>> SetUserRolesAsync(
        Guid projectId,
        Guid userId,
        IReadOnlyList<Guid>? roleIds,
        CancellationToken cancellationToken = default)
    {
        var resolved = await ResolveAsync(projectId, cancellationToken);
        if (!resolved.Succeeded)
        {
            return Fail<bool>(resolved);
        }

        var updated = await admin.SetUserRolesAsync(
            resolved.Value!,
            userId,
            roleIds?.Where(id => id != Guid.Empty).Distinct().ToArray() ?? [],
            cancellationToken);

        if (!updated)
        {
            return ControlResult<bool>.Fail(ControlErrorCode.NotFound, "The user was not found.");
        }

        await AuditAsync(resolved.Value!, userId, "admin.user_roles_updated", null, cancellationToken);
        return ControlResult<bool>.Ok(true);
    }

    public async Task<ControlResult<AuthSessionPage>> ListSessionsAsync(
        Guid projectId,
        Guid? userId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var resolved = await ResolveAsync(projectId, cancellationToken);
        if (!resolved.Succeeded)
        {
            return Fail<AuthSessionPage>(resolved);
        }

        var (safePage, safePageSize) = NormalizePagination(page, pageSize);
        var result = await admin.ListSessionsAsync(
            resolved.Value!,
            userId,
            safePage,
            safePageSize,
            cancellationToken);

        return ControlResult<AuthSessionPage>.Ok(result);
    }

    public async Task<ControlResult<bool>> RevokeSessionAsync(
        Guid projectId,
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        var resolved = await ResolveAsync(projectId, cancellationToken);
        if (!resolved.Succeeded)
        {
            return Fail<bool>(resolved);
        }

        var revoked = await admin.RevokeSessionAsync(resolved.Value!, sessionId, cancellationToken);
        if (!revoked)
        {
            return ControlResult<bool>.Fail(ControlErrorCode.NotFound, "The session was not found.");
        }

        await AuditAsync(resolved.Value!, null, "admin.session_revoked", sessionId.ToString(), cancellationToken);
        return ControlResult<bool>.Ok(true);
    }

    public async Task<ControlResult<int>> RevokeUserSessionsAsync(
        Guid projectId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var resolved = await ResolveAsync(projectId, cancellationToken);
        if (!resolved.Succeeded)
        {
            return Fail<int>(resolved);
        }

        var count = await admin.RevokeUserSessionsAsync(resolved.Value!, userId, cancellationToken);
        await AuditAsync(
            resolved.Value!,
            userId,
            "admin.user_sessions_revoked",
            count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            cancellationToken);

        return ControlResult<int>.Ok(count);
    }

    public async Task<ControlResult<IReadOnlyList<AuthRoleItem>>> ListRolesAsync(
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        var resolved = await ResolveAsync(projectId, cancellationToken);
        if (!resolved.Succeeded)
        {
            return Fail<IReadOnlyList<AuthRoleItem>>(resolved);
        }

        return ControlResult<IReadOnlyList<AuthRoleItem>>.Ok(
            await admin.ListRolesAsync(resolved.Value!, cancellationToken));
    }

    public async Task<ControlResult<AuthRoleItem>> CreateRoleAsync(
        Guid projectId,
        AuthRoleWrite request,
        CancellationToken cancellationToken = default)
    {
        var resolved = await ResolveAsync(projectId, cancellationToken);
        if (!resolved.Succeeded)
        {
            return Fail<AuthRoleItem>(resolved);
        }

        var nameError = ValidateName(request.Name, "Role");
        if (nameError is not null)
        {
            return ControlResult<AuthRoleItem>.Fail(ControlErrorCode.Validation, nameError);
        }

        var created = await admin.CreateRoleAsync(
            resolved.Value!,
            request.Name.Trim(),
            string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            cancellationToken);

        if (created is null)
        {
            return ControlResult<AuthRoleItem>.Fail(ControlErrorCode.Conflict, "A role with this name already exists.");
        }

        await AuditAsync(resolved.Value!, null, "admin.role_created", created.Name, cancellationToken);
        return ControlResult<AuthRoleItem>.Ok(created);
    }

    public async Task<ControlResult<AuthRoleItem>> UpdateRoleAsync(
        Guid projectId,
        Guid roleId,
        AuthRoleWrite request,
        CancellationToken cancellationToken = default)
    {
        var resolved = await ResolveAsync(projectId, cancellationToken);
        if (!resolved.Succeeded)
        {
            return Fail<AuthRoleItem>(resolved);
        }

        var nameError = ValidateName(request.Name, "Role");
        if (nameError is not null)
        {
            return ControlResult<AuthRoleItem>.Fail(ControlErrorCode.Validation, nameError);
        }

        var updated = await admin.UpdateRoleAsync(
            resolved.Value!,
            roleId,
            request.Name.Trim(),
            string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            cancellationToken);

        if (updated is null)
        {
            return ControlResult<AuthRoleItem>.Fail(
                ControlErrorCode.Conflict,
                "The role does not exist or the name is already used.");
        }

        await AuditAsync(resolved.Value!, null, "admin.role_updated", updated.Name, cancellationToken);
        return ControlResult<AuthRoleItem>.Ok(updated);
    }

    public async Task<ControlResult<bool>> DeleteRoleAsync(
        Guid projectId,
        Guid roleId,
        CancellationToken cancellationToken = default)
    {
        var resolved = await ResolveAsync(projectId, cancellationToken);
        if (!resolved.Succeeded)
        {
            return Fail<bool>(resolved);
        }

        var deleted = await admin.DeleteRoleAsync(resolved.Value!, roleId, cancellationToken);
        if (!deleted)
        {
            return ControlResult<bool>.Fail(ControlErrorCode.NotFound, "The role was not found.");
        }

        await AuditAsync(resolved.Value!, null, "admin.role_deleted", roleId.ToString(), cancellationToken);
        return ControlResult<bool>.Ok(true);
    }

    public async Task<ControlResult<IReadOnlyList<AuthPermissionItem>>> ListPermissionsAsync(
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        var resolved = await ResolveAsync(projectId, cancellationToken);
        if (!resolved.Succeeded)
        {
            return Fail<IReadOnlyList<AuthPermissionItem>>(resolved);
        }

        return ControlResult<IReadOnlyList<AuthPermissionItem>>.Ok(
            await admin.ListPermissionsAsync(resolved.Value!, cancellationToken));
    }

    public async Task<ControlResult<AuthPermissionItem>> CreatePermissionAsync(
        Guid projectId,
        AuthPermissionWrite request,
        CancellationToken cancellationToken = default)
    {
        var resolved = await ResolveAsync(projectId, cancellationToken);
        if (!resolved.Succeeded)
        {
            return Fail<AuthPermissionItem>(resolved);
        }

        var nameError = ValidateName(request.Name, "Permission");
        if (nameError is not null)
        {
            return ControlResult<AuthPermissionItem>.Fail(ControlErrorCode.Validation, nameError);
        }

        var resourceError = ValidateName(request.Resource, "Resource");
        if (resourceError is not null)
        {
            return ControlResult<AuthPermissionItem>.Fail(ControlErrorCode.Validation, resourceError);
        }

        var actionError = ValidateName(request.Action, "Action");
        if (actionError is not null)
        {
            return ControlResult<AuthPermissionItem>.Fail(ControlErrorCode.Validation, actionError);
        }

        var created = await admin.CreatePermissionAsync(
            resolved.Value!,
            request.Name.Trim(),
            request.Resource.Trim(),
            request.Action.Trim(),
            string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            cancellationToken);

        if (created is null)
        {
            return ControlResult<AuthPermissionItem>.Fail(
                ControlErrorCode.Conflict,
                "A permission with this name already exists.");
        }

        await AuditAsync(resolved.Value!, null, "admin.permission_created", created.Name, cancellationToken);
        return ControlResult<AuthPermissionItem>.Ok(created);
    }

    public async Task<ControlResult<bool>> DeletePermissionAsync(
        Guid projectId,
        Guid permissionId,
        CancellationToken cancellationToken = default)
    {
        var resolved = await ResolveAsync(projectId, cancellationToken);
        if (!resolved.Succeeded)
        {
            return Fail<bool>(resolved);
        }

        var deleted = await admin.DeletePermissionAsync(resolved.Value!, permissionId, cancellationToken);
        if (!deleted)
        {
            return ControlResult<bool>.Fail(ControlErrorCode.NotFound, "The permission was not found.");
        }

        await AuditAsync(resolved.Value!, null, "admin.permission_deleted", permissionId.ToString(), cancellationToken);
        return ControlResult<bool>.Ok(true);
    }

    public async Task<ControlResult<IReadOnlyList<Guid>>> ListRolePermissionsAsync(
        Guid projectId,
        Guid roleId,
        CancellationToken cancellationToken = default)
    {
        var resolved = await ResolveAsync(projectId, cancellationToken);
        if (!resolved.Succeeded)
        {
            return Fail<IReadOnlyList<Guid>>(resolved);
        }

        return ControlResult<IReadOnlyList<Guid>>.Ok(
            await admin.ListRolePermissionIdsAsync(resolved.Value!, roleId, cancellationToken));
    }

    public async Task<ControlResult<bool>> SetRolePermissionsAsync(
        Guid projectId,
        Guid roleId,
        IReadOnlyList<Guid>? permissionIds,
        CancellationToken cancellationToken = default)
    {
        var resolved = await ResolveAsync(projectId, cancellationToken);
        if (!resolved.Succeeded)
        {
            return Fail<bool>(resolved);
        }

        var updated = await admin.SetRolePermissionsAsync(
            resolved.Value!,
            roleId,
            permissionIds?.Where(id => id != Guid.Empty).Distinct().ToArray() ?? [],
            cancellationToken);

        if (!updated)
        {
            return ControlResult<bool>.Fail(ControlErrorCode.NotFound, "The role was not found.");
        }

        await AuditAsync(resolved.Value!, null, "admin.role_permissions_updated", roleId.ToString(), cancellationToken);
        return ControlResult<bool>.Ok(true);
    }

    public async Task<ControlResult<AuthSettingsModel>> GetSettingsAsync(
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        var resolved = await ResolveAsync(projectId, cancellationToken);
        if (!resolved.Succeeded)
        {
            return Fail<AuthSettingsModel>(resolved);
        }

        return ControlResult<AuthSettingsModel>.Ok(
            await admin.GetSettingsAsync(resolved.Value!, cancellationToken));
    }

    public async Task<ControlResult<AuthSettingsModel>> UpdateSettingsAsync(
        Guid projectId,
        AuthSettingsUpdate update,
        CancellationToken cancellationToken = default)
    {
        var resolved = await ResolveAsync(projectId, cancellationToken);
        if (!resolved.Succeeded)
        {
            return Fail<AuthSettingsModel>(resolved);
        }

        if (update.PasswordMinLength is < 6 or > 128)
        {
            return ControlResult<AuthSettingsModel>.Fail(
                ControlErrorCode.Validation,
                "passwordMinLength must be between 6 and 128.");
        }

        if (update.AccessTokenLifetimeMinutes is < 5 or > 1440)
        {
            return ControlResult<AuthSettingsModel>.Fail(
                ControlErrorCode.Validation,
                "accessTokenLifetimeMinutes must be between 5 and 1440.");
        }

        if (update.RefreshTokenLifetimeDays is < 1 or > 365)
        {
            return ControlResult<AuthSettingsModel>.Fail(
                ControlErrorCode.Validation,
                "refreshTokenLifetimeDays must be between 1 and 365.");
        }

        if (update.RedirectUrls is { Count: > 20 })
        {
            return ControlResult<AuthSettingsModel>.Fail(
                ControlErrorCode.Validation,
                "redirectUrls cannot contain more than 20 entries.");
        }

        if (update.RedirectUrls is not null &&
            update.RedirectUrls.Any(url => !IsValidUrl(url)))
        {
            return ControlResult<AuthSettingsModel>.Fail(
                ControlErrorCode.Validation,
                "Every redirect URL must be an absolute http(s) URL or a path starting with '/'.");
        }

        var settings = await admin.UpdateSettingsAsync(resolved.Value!, update, cancellationToken);
        await AuditAsync(resolved.Value!, null, "admin.settings_updated", null, cancellationToken);
        return ControlResult<AuthSettingsModel>.Ok(settings);
    }

    public async Task<ControlResult<AuthAuditPage>> ListAuditAsync(
        Guid projectId,
        string? action,
        Guid? userId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var resolved = await ResolveAsync(projectId, cancellationToken);
        if (!resolved.Succeeded)
        {
            return Fail<AuthAuditPage>(resolved);
        }

        var (safePage, safePageSize) = NormalizePagination(page, pageSize);
        return ControlResult<AuthAuditPage>.Ok(await admin.ListAuditAsync(
            resolved.Value!,
            string.IsNullOrWhiteSpace(action) ? null : action.Trim(),
            userId,
            safePage,
            safePageSize,
            cancellationToken));
    }

    private async Task<ControlResult<ProjectResourceNames>> ResolveAsync(
        Guid projectId,
        CancellationToken cancellationToken)
    {
        var (names, error) = await resolver.ResolveAsync(projectId, cancellationToken);
        return names is not null
            ? ControlResult<ProjectResourceNames>.Ok(names)
            : ControlResult<ProjectResourceNames>.Fail(error!.Code, error.Message, error.Hint);
    }

    private static ControlResult<T> Fail<T>(ControlResult<ProjectResourceNames> resolved) =>
        ControlResult<T>.Fail(resolved.Error!.Code, resolved.Error.Message, resolved.Error.Hint);

    private static (int Page, int PageSize) NormalizePagination(int page, int pageSize)
    {
        var safePage = page < 1 ? 1 : page;
        var safePageSize = pageSize is < 1 or > MaxPageSize ? 25 : pageSize;
        return (safePage, safePageSize);
    }

    private static string? ValidateEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return "An email is required.";
        }

        var trimmed = email.Trim();
        if (trimmed.Length > 254)
        {
            return "The email cannot exceed 254 characters.";
        }

        try
        {
            var parsed = new MailAddress(trimmed);
            return string.Equals(parsed.Address, trimmed, StringComparison.OrdinalIgnoreCase)
                ? null
                : "The email address is not valid.";
        }
        catch (FormatException)
        {
            return "The email address is not valid.";
        }
    }

    private static string? ValidatePassword(string? password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < MinPasswordLength)
        {
            return $"Password must be at least {MinPasswordLength} characters.";
        }

        return password.Length > MaxPasswordLength
            ? $"Password cannot exceed {MaxPasswordLength} characters."
            : null;
    }

    private static string? ValidateName(string? value, string label)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return $"{label} name is required.";
        }

        return value.Trim().Length > 64
            ? $"{label} name cannot exceed 64 characters."
            : null;
    }

    private static (string? Value, string? Error) NormalizeOptional(
        string? value,
        int maxLength,
        string label)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return (null, null);
        }

        var trimmed = value.Trim();
        return trimmed.Length > maxLength
            ? (null, $"{label} cannot exceed {maxLength} characters.")
            : (trimmed, null);
    }

    private static bool IsValidUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        return trimmed.StartsWith('/') ||
               (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps));
    }

    private async Task AuditAsync(
        ProjectResourceNames names,
        Guid? userId,
        string action,
        string? details,
        CancellationToken cancellationToken)
    {
        try
        {
            await admin.WriteAuditAsync(names, userId, action, details, cancellationToken);
        }
        catch (Exception exception)
        {
            // Administrative audit is best-effort: losing one event must not undo a
            // successful change, but it must be visible in the host log.
            logger.LogWarning(
                exception,
                "Could not write auth audit event {Action} for database {DatabaseName}.",
                action,
                names.DatabaseName);
        }
    }
}
