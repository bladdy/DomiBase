using DomiBase.Api.Http;
using DomiBase.Application.Auth.Admin;

namespace DomiBase.Api.Endpoints;

/// <summary>
/// Control Plane administration of the per-project <c>auth</c> schema: end users, sessions,
/// roles, permissions, settings and audit events. Every route is protected by
/// <see cref="Security.AdminAuthenticationMiddleware"/> and lives under <c>/api/v1</c>; it is
/// never reachable from the Runtime Plane or with a public API key.
/// </summary>
public static class AuthAdminEndpoints
{
    public static IEndpointRouteBuilder MapAuthAdminEndpoints(
        this IEndpointRouteBuilder app,
        bool enabled)
    {
        if (!enabled)
        {
            return app;
        }

        var group = app.MapGroup("/api/v1/projects/{projectId:guid}/auth").WithTags("Auth Control");

        // Users ---------------------------------------------------------------------------
        group.MapGet("/users", async (
                Guid projectId,
                string? search,
                string? status,
                int? page,
                int? pageSize,
                AuthAdminService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.ListUsersAsync(
                    projectId,
                    search,
                    status,
                    page ?? 1,
                    pageSize ?? 25,
                    cancellationToken);
                return ControlResultMapper.ToHttp(result, pageResult => Results.Ok(pageResult));
            })
            .WithName("ControlListAuthUsers");

        group.MapGet("/users/{userId:guid}", async (
                Guid projectId,
                Guid userId,
                AuthAdminService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.GetUserAsync(projectId, userId, cancellationToken);
                return ControlResultMapper.ToHttp(result, user => Results.Ok(user));
            })
            .WithName("ControlGetAuthUser");

        group.MapPost("/users", async (
                Guid projectId,
                AuthUserCreate request,
                AuthAdminService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.CreateUserAsync(projectId, request, cancellationToken);
                return ControlResultMapper.ToHttp(
                    result,
                    user => Results.Created(
                        $"/api/v1/projects/{projectId}/auth/users/{user.Id}",
                        user));
            })
            .WithName("ControlCreateAuthUser");

        group.MapPatch("/users/{userId:guid}", async (
                Guid projectId,
                Guid userId,
                AuthUserUpdate request,
                AuthAdminService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.UpdateUserAsync(
                    projectId,
                    userId,
                    request,
                    cancellationToken);
                return ControlResultMapper.ToHttp(result, user => Results.Ok(user));
            })
            .WithName("ControlUpdateAuthUser");

        group.MapDelete("/users/{userId:guid}", async (
                Guid projectId,
                Guid userId,
                AuthAdminService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.DeleteUserAsync(projectId, userId, cancellationToken);
                return ControlResultMapper.ToHttp(result, _ => Results.NoContent());
            })
            .WithName("ControlDeleteAuthUser");

        group.MapPut("/users/{userId:guid}/password", async (
                Guid projectId,
                Guid userId,
                SetPasswordRequest request,
                AuthAdminService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.SetPasswordAsync(
                    projectId,
                    userId,
                    request.Password,
                    cancellationToken);
                return ControlResultMapper.ToHttp(result, _ => Results.NoContent());
            })
            .WithName("ControlSetAuthUserPassword");

        group.MapPut("/users/{userId:guid}/roles", async (
                Guid projectId,
                Guid userId,
                SetRolesRequest request,
                AuthAdminService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.SetUserRolesAsync(
                    projectId,
                    userId,
                    request.RoleIds,
                    cancellationToken);
                return ControlResultMapper.ToHttp(result, _ => Results.NoContent());
            })
            .WithName("ControlSetAuthUserRoles");

        group.MapDelete("/users/{userId:guid}/sessions", async (
                Guid projectId,
                Guid userId,
                AuthAdminService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.RevokeUserSessionsAsync(
                    projectId,
                    userId,
                    cancellationToken);
                return ControlResultMapper.ToHttp(
                    result,
                    revoked => Results.Ok(new { revoked }));
            })
            .WithName("ControlRevokeAuthUserSessions");

        // Sessions ------------------------------------------------------------------------
        group.MapGet("/sessions", async (
                Guid projectId,
                Guid? userId,
                int? page,
                int? pageSize,
                AuthAdminService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.ListSessionsAsync(
                    projectId,
                    userId,
                    page ?? 1,
                    pageSize ?? 25,
                    cancellationToken);
                return ControlResultMapper.ToHttp(result, sessions => Results.Ok(sessions));
            })
            .WithName("ControlListAuthSessions");

        group.MapDelete("/sessions/{sessionId:guid}", async (
                Guid projectId,
                Guid sessionId,
                AuthAdminService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.RevokeSessionAsync(projectId, sessionId, cancellationToken);
                return ControlResultMapper.ToHttp(result, _ => Results.NoContent());
            })
            .WithName("ControlRevokeAuthSession");

        // Roles ---------------------------------------------------------------------------
        group.MapGet("/roles", async (
                Guid projectId,
                AuthAdminService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.ListRolesAsync(projectId, cancellationToken);
                return ControlResultMapper.ToHttp(result, roles => Results.Ok(roles));
            })
            .WithName("ControlListAuthRoles");

        group.MapPost("/roles", async (
                Guid projectId,
                AuthRoleWrite request,
                AuthAdminService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.CreateRoleAsync(projectId, request, cancellationToken);
                return ControlResultMapper.ToHttp(
                    result,
                    role => Results.Created($"/api/v1/projects/{projectId}/auth/roles/{role.Id}", role));
            })
            .WithName("ControlCreateAuthRole");

        group.MapPatch("/roles/{roleId:guid}", async (
                Guid projectId,
                Guid roleId,
                AuthRoleWrite request,
                AuthAdminService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.UpdateRoleAsync(
                    projectId,
                    roleId,
                    request,
                    cancellationToken);
                return ControlResultMapper.ToHttp(result, role => Results.Ok(role));
            })
            .WithName("ControlUpdateAuthRole");

        group.MapDelete("/roles/{roleId:guid}", async (
                Guid projectId,
                Guid roleId,
                AuthAdminService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.DeleteRoleAsync(projectId, roleId, cancellationToken);
                return ControlResultMapper.ToHttp(result, _ => Results.NoContent());
            })
            .WithName("ControlDeleteAuthRole");

        group.MapGet("/roles/{roleId:guid}/permissions", async (
                Guid projectId,
                Guid roleId,
                AuthAdminService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.ListRolePermissionsAsync(
                    projectId,
                    roleId,
                    cancellationToken);
                return ControlResultMapper.ToHttp(
                    result,
                    ids => Results.Ok(new { permissionIds = ids }));
            })
            .WithName("ControlListAuthRolePermissions");

        group.MapPut("/roles/{roleId:guid}/permissions", async (
                Guid projectId,
                Guid roleId,
                SetPermissionsRequest request,
                AuthAdminService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.SetRolePermissionsAsync(
                    projectId,
                    roleId,
                    request.PermissionIds,
                    cancellationToken);
                return ControlResultMapper.ToHttp(result, _ => Results.NoContent());
            })
            .WithName("ControlSetAuthRolePermissions");

        // Permissions ---------------------------------------------------------------------
        group.MapGet("/permissions", async (
                Guid projectId,
                AuthAdminService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.ListPermissionsAsync(projectId, cancellationToken);
                return ControlResultMapper.ToHttp(result, permissions => Results.Ok(permissions));
            })
            .WithName("ControlListAuthPermissions");

        group.MapPost("/permissions", async (
                Guid projectId,
                AuthPermissionWrite request,
                AuthAdminService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.CreatePermissionAsync(
                    projectId,
                    request,
                    cancellationToken);
                return ControlResultMapper.ToHttp(
                    result,
                    permission => Results.Created(
                        $"/api/v1/projects/{projectId}/auth/permissions/{permission.Id}",
                        permission));
            })
            .WithName("ControlCreateAuthPermission");

        group.MapDelete("/permissions/{permissionId:guid}", async (
                Guid projectId,
                Guid permissionId,
                AuthAdminService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.DeletePermissionAsync(
                    projectId,
                    permissionId,
                    cancellationToken);
                return ControlResultMapper.ToHttp(result, _ => Results.NoContent());
            })
            .WithName("ControlDeleteAuthPermission");

        // Settings ------------------------------------------------------------------------
        group.MapGet("/settings", async (
                Guid projectId,
                AuthAdminService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.GetSettingsAsync(projectId, cancellationToken);
                return ControlResultMapper.ToHttp(result, settings => Results.Ok(settings));
            })
            .WithName("ControlGetAuthSettings");

        group.MapPatch("/settings", async (
                Guid projectId,
                AuthSettingsUpdate request,
                AuthAdminService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.UpdateSettingsAsync(
                    projectId,
                    request,
                    cancellationToken);
                return ControlResultMapper.ToHttp(result, settings => Results.Ok(settings));
            })
            .WithName("ControlUpdateAuthSettings");

        // Audit ---------------------------------------------------------------------------
        group.MapGet("/audit", async (
                Guid projectId,
                string? action,
                Guid? userId,
                int? page,
                int? pageSize,
                AuthAdminService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.ListAuditAsync(
                    projectId,
                    action,
                    userId,
                    page ?? 1,
                    pageSize ?? 25,
                    cancellationToken);
                return ControlResultMapper.ToHttp(result, audit => Results.Ok(audit));
            })
            .WithName("ControlListAuthAudit");

        return app;
    }

    public sealed record SetPasswordRequest(string? Password);

    public sealed record SetRolesRequest(IReadOnlyList<Guid>? RoleIds);

    public sealed record SetPermissionsRequest(IReadOnlyList<Guid>? PermissionIds);
}
