using System.Data;
using DomiBase.Application.Auth.Admin;
using DomiBase.Application.Projects;
using Npgsql;
using NpgsqlTypes;

namespace DomiBase.Provisioning;

/// <summary>
/// Privileged SQL access to the per-project <c>auth</c> schema. It opens the project database
/// with the provisioning connection and switches to the project owner role, so objects stay
/// owned by the project and the runtime login keeps the minimum grants.
/// </summary>
public sealed class NpgsqlProjectAuthAdmin(IProvisioningConnectionFactory connectionFactory)
    : IProjectAuthAdmin
{
    private const string UserSelect = """
        SELECT u.id, u.email, u.display_name, u.phone,
               CASE WHEN COALESCE(u.password_hash, '') <> ''
                    THEN ARRAY['email']::text[] ELSE ARRAY[]::text[] END AS providers,
               COALESCE((SELECT array_agg(ur.role_id) FROM auth.user_roles ur WHERE ur.user_id = u.id),
                        ARRAY[]::uuid[]) AS role_ids,
               COALESCE((SELECT array_agg(r.name ORDER BY r.name)
                         FROM auth.user_roles ur JOIN auth.roles r ON r.id = ur.role_id
                         WHERE ur.user_id = u.id), ARRAY[]::text[]) AS role_names,
               u.email_verified_at, u.last_sign_in_at, u.banned_until, u.disabled_at, u.created_at
        FROM auth.users u
        """;

    public async Task<AuthUserPage> ListUsersAsync(
        ProjectResourceNames names,
        string? search,
        string? status,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsOwnerAsync(names, cancellationToken);

        var pattern = search is null ? null : $"%{EscapeLike(search)}%";
        const string filter = """
            WHERE (@search IS NULL
                   OR u.email ILIKE @pattern ESCAPE '\'
                   OR COALESCE(u.display_name, '') ILIKE @pattern ESCAPE '\')
              AND (@status IS NULL
                   OR (@status = 'active' AND u.disabled_at IS NULL
                       AND (u.banned_until IS NULL OR u.banned_until <= now()))
                   OR (@status = 'disabled' AND u.disabled_at IS NOT NULL)
                   OR (@status = 'banned' AND u.banned_until IS NOT NULL AND u.banned_until > now()))
            """;

        int total;
        await using (var countCommand = new NpgsqlCommand(
                         $"SELECT count(*) FROM auth.users u {filter}", connection))
        {
            AddUserFilterParameters(countCommand, search, pattern, status);
            total = Convert.ToInt32(await countCommand.ExecuteScalarAsync(cancellationToken));
        }

        var items = new List<AuthUserListItem>();
        await using (var command = new NpgsqlCommand(
                         $"{UserSelect} {filter} ORDER BY u.created_at DESC LIMIT @limit OFFSET @offset",
                         connection))
        {
            AddUserFilterParameters(command, search, pattern, status);
            command.Parameters.AddWithValue("limit", pageSize);
            command.Parameters.AddWithValue("offset", (page - 1) * pageSize);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                items.Add(ReadUser(reader));
            }
        }

        return new AuthUserPage(items, page, pageSize, total);
    }

    public async Task<AuthUserListItem?> FindUserAsync(
        ProjectResourceNames names,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsOwnerAsync(names, cancellationToken);
        await using var command = new NpgsqlCommand($"{UserSelect} WHERE u.id = @id", connection);
        command.Parameters.Add(Uuid("id", userId));

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadUser(reader) : null;
    }

    public async Task<Guid?> CreateUserAsync(
        ProjectResourceNames names,
        string normalizedEmail,
        string passwordHash,
        string? displayName,
        string? phone,
        bool emailConfirmed,
        IReadOnlyList<Guid> roleIds,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsOwnerAsync(names, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        var userId = Guid.CreateVersion7();

        await using (var command = new NpgsqlCommand(
                         """
                         INSERT INTO auth.users
                             (id, email, password_hash, display_name, phone, email_verified_at)
                         VALUES
                             (@id, @email, @passwordHash, @displayName, @phone,
                              CASE WHEN @emailConfirmed THEN now() ELSE NULL END)
                         ON CONFLICT (lower(email)) DO NOTHING
                         RETURNING id
                         """,
                         connection,
                         transaction))
        {
            command.Parameters.Add(Uuid("id", userId));
            command.Parameters.Add(Text("email", normalizedEmail));
            command.Parameters.Add(Text("passwordHash", passwordHash));
            command.Parameters.Add(Text("displayName", displayName));
            command.Parameters.Add(Text("phone", phone));
            command.Parameters.Add(Bool("emailConfirmed", emailConfirmed));

            var inserted = await command.ExecuteScalarAsync(cancellationToken);
            if (inserted is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return null;
            }
        }

        await InsertUserRolesAsync(connection, transaction, userId, roleIds, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return userId;
    }

    public async Task<bool> UpdateUserAsync(
        ProjectResourceNames names,
        Guid userId,
        string? displayName,
        string? phone,
        bool? emailConfirmed,
        bool? disabled,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsOwnerAsync(names, cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            UPDATE auth.users SET
                display_name = COALESCE(@displayName, display_name),
                phone = COALESCE(@phone, phone),
                email_verified_at = CASE
                    WHEN @emailConfirmed IS NULL THEN email_verified_at
                    WHEN @emailConfirmed THEN COALESCE(email_verified_at, now())
                    ELSE NULL END,
                disabled_at = CASE
                    WHEN @disabled IS NULL THEN disabled_at
                    WHEN @disabled THEN COALESCE(disabled_at, now())
                    ELSE NULL END,
                updated_at = now()
            WHERE id = @id
            """,
            connection);
        command.Parameters.Add(Uuid("id", userId));
        command.Parameters.Add(Text("displayName", displayName));
        command.Parameters.Add(Text("phone", phone));
        command.Parameters.Add(Bool("emailConfirmed", emailConfirmed));
        command.Parameters.Add(Bool("disabled", disabled));

        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    public async Task<bool> SetPasswordAsync(
        ProjectResourceNames names,
        Guid userId,
        string passwordHash,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsOwnerAsync(names, cancellationToken);
        await using var command = new NpgsqlCommand(
            "UPDATE auth.users SET password_hash = @passwordHash, updated_at = now() WHERE id = @id",
            connection);
        command.Parameters.Add(Uuid("id", userId));
        command.Parameters.Add(Text("passwordHash", passwordHash));

        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    public async Task<bool> DeleteUserAsync(
        ProjectResourceNames names,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsOwnerAsync(names, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        // Audit history is part of the project record and must survive the user. Both
        // references are nullable, so detach them instead of blocking the deletion.
        foreach (var sql in new[]
                 {
                     "UPDATE auth.audit_events SET user_id = NULL WHERE user_id = @id",
                     "UPDATE auth.invitations SET invited_by = NULL WHERE invited_by = @id"
                 })
        {
            await using var detach = new NpgsqlCommand(sql, connection, transaction);
            detach.Parameters.Add(Uuid("id", userId));
            await detach.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var command = new NpgsqlCommand(
            "DELETE FROM auth.users WHERE id = @id",
            connection,
            transaction);
        command.Parameters.Add(Uuid("id", userId));
        var deleted = await command.ExecuteNonQueryAsync(cancellationToken) > 0;

        if (deleted)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        else
        {
            await transaction.RollbackAsync(cancellationToken);
        }

        return deleted;
    }

    public async Task<bool> SetUserRolesAsync(
        ProjectResourceNames names,
        Guid userId,
        IReadOnlyList<Guid> roleIds,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsOwnerAsync(names, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        await using (var existsCommand = new NpgsqlCommand(
                         "SELECT 1 FROM auth.users WHERE id = @id",
                         connection,
                         transaction))
        {
            existsCommand.Parameters.Add(Uuid("id", userId));
            if (await existsCommand.ExecuteScalarAsync(cancellationToken) is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return false;
            }
        }

        await using (var deleteCommand = new NpgsqlCommand(
                         "DELETE FROM auth.user_roles WHERE user_id = @id",
                         connection,
                         transaction))
        {
            deleteCommand.Parameters.Add(Uuid("id", userId));
            await deleteCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await InsertUserRolesAsync(connection, transaction, userId, roleIds, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<AuthSessionPage> ListSessionsAsync(
        ProjectResourceNames names,
        Guid? userId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsOwnerAsync(names, cancellationToken);

        const string filter = "WHERE (@userId IS NULL OR t.user_id = @userId)";

        int total;
        await using (var countCommand = new NpgsqlCommand(
                         $"SELECT count(*) FROM auth.refresh_tokens t {filter}", connection))
        {
            countCommand.Parameters.Add(Uuid("userId", userId));
            total = Convert.ToInt32(await countCommand.ExecuteScalarAsync(cancellationToken));
        }

        var items = new List<AuthSessionItem>();
        await using (var command = new NpgsqlCommand(
                         $"""
                          SELECT t.id, t.user_id, u.email, t.created_at, t.last_used_at,
                                 t.expires_at, t.consumed_at, t.revoked_at, t.user_agent, t.ip
                          FROM auth.refresh_tokens t
                          JOIN auth.users u ON u.id = t.user_id
                          {filter}
                          ORDER BY t.created_at DESC
                          LIMIT @limit OFFSET @offset
                          """,
                         connection))
        {
            command.Parameters.Add(Uuid("userId", userId));
            command.Parameters.AddWithValue("limit", pageSize);
            command.Parameters.AddWithValue("offset", (page - 1) * pageSize);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                items.Add(new AuthSessionItem(
                    reader.GetGuid(0),
                    reader.GetGuid(1),
                    reader.GetString(2),
                    reader.GetDateTime(3),
                    reader.IsDBNull(4) ? null : reader.GetDateTime(4),
                    reader.GetDateTime(5),
                    reader.IsDBNull(6) ? null : reader.GetDateTime(6),
                    reader.IsDBNull(7) ? null : reader.GetDateTime(7),
                    reader.IsDBNull(8) ? null : reader.GetString(8),
                    reader.IsDBNull(9) ? null : reader.GetString(9)));
            }
        }

        return new AuthSessionPage(items, page, pageSize, total);
    }

    public async Task<bool> RevokeSessionAsync(
        ProjectResourceNames names,
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsOwnerAsync(names, cancellationToken);
        await using var command = new NpgsqlCommand(
            "UPDATE auth.refresh_tokens SET revoked_at = COALESCE(revoked_at, now()) WHERE id = @id",
            connection);
        command.Parameters.Add(Uuid("id", sessionId));

        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    public async Task<int> RevokeUserSessionsAsync(
        ProjectResourceNames names,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsOwnerAsync(names, cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            UPDATE auth.refresh_tokens
            SET revoked_at = now()
            WHERE user_id = @userId AND revoked_at IS NULL AND consumed_at IS NULL
            """,
            connection);
        command.Parameters.Add(Uuid("userId", userId));

        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AuthRoleItem>> ListRolesAsync(
        ProjectResourceNames names,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsOwnerAsync(names, cancellationToken);
        await using var command = new NpgsqlCommand(
            $"{RoleSelect} ORDER BY r.name",
            connection);

        var items = new List<AuthRoleItem>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            items.Add(ReadRole(reader));
        }

        return items;
    }

    public async Task<AuthRoleItem?> CreateRoleAsync(
        ProjectResourceNames names,
        string name,
        string? description,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsOwnerAsync(names, cancellationToken);

        try
        {
            await using var command = new NpgsqlCommand(
                """
                INSERT INTO auth.roles (name, description)
                VALUES (@name, @description)
                RETURNING id, name, description, created_at, 0::int, 0::int
                """,
                connection);
            command.Parameters.Add(Text("name", name));
            command.Parameters.Add(Text("description", description));

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            return await reader.ReadAsync(cancellationToken) ? ReadRole(reader) : null;
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return null;
        }
    }

    public async Task<AuthRoleItem?> UpdateRoleAsync(
        ProjectResourceNames names,
        Guid roleId,
        string name,
        string? description,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsOwnerAsync(names, cancellationToken);

        try
        {
            await using var command = new NpgsqlCommand(
                """
                UPDATE auth.roles SET name = @name, description = @description
                WHERE id = @id
                RETURNING id, name, description, created_at,
                    (SELECT count(*) FROM auth.user_roles ur WHERE ur.role_id = auth.roles.id)::int,
                    (SELECT count(*) FROM auth.role_permissions rp WHERE rp.role_id = auth.roles.id)::int
                """,
                connection);
            command.Parameters.Add(Uuid("id", roleId));
            command.Parameters.Add(Text("name", name));
            command.Parameters.Add(Text("description", description));

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            return await reader.ReadAsync(cancellationToken) ? ReadRole(reader) : null;
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return null;
        }
    }

    public async Task<bool> DeleteRoleAsync(
        ProjectResourceNames names,
        Guid roleId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsOwnerAsync(names, cancellationToken);
        await using var command = new NpgsqlCommand("DELETE FROM auth.roles WHERE id = @id", connection);
        command.Parameters.Add(Uuid("id", roleId));

        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    public async Task<IReadOnlyList<AuthPermissionItem>> ListPermissionsAsync(
        ProjectResourceNames names,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsOwnerAsync(names, cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT id, name, resource, action, description, created_at
            FROM auth.permissions
            ORDER BY resource, action, name
            """,
            connection);

        var items = new List<AuthPermissionItem>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            items.Add(ReadPermission(reader));
        }

        return items;
    }

    public async Task<AuthPermissionItem?> CreatePermissionAsync(
        ProjectResourceNames names,
        string name,
        string resource,
        string action,
        string? description,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsOwnerAsync(names, cancellationToken);

        try
        {
            await using var command = new NpgsqlCommand(
                """
                INSERT INTO auth.permissions (name, resource, action, description)
                VALUES (@name, @resource, @action, @description)
                RETURNING id, name, resource, action, description, created_at
                """,
                connection);
            command.Parameters.Add(Text("name", name));
            command.Parameters.Add(Text("resource", resource));
            command.Parameters.Add(Text("action", action));
            command.Parameters.Add(Text("description", description));

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            return await reader.ReadAsync(cancellationToken) ? ReadPermission(reader) : null;
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return null;
        }
    }

    public async Task<bool> DeletePermissionAsync(
        ProjectResourceNames names,
        Guid permissionId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsOwnerAsync(names, cancellationToken);
        await using var command = new NpgsqlCommand(
            "DELETE FROM auth.permissions WHERE id = @id",
            connection);
        command.Parameters.Add(Uuid("id", permissionId));

        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    public async Task<bool> SetRolePermissionsAsync(
        ProjectResourceNames names,
        Guid roleId,
        IReadOnlyList<Guid> permissionIds,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsOwnerAsync(names, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        await using (var existsCommand = new NpgsqlCommand(
                         "SELECT 1 FROM auth.roles WHERE id = @id",
                         connection,
                         transaction))
        {
            existsCommand.Parameters.Add(Uuid("id", roleId));
            if (await existsCommand.ExecuteScalarAsync(cancellationToken) is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return false;
            }
        }

        await using (var deleteCommand = new NpgsqlCommand(
                         "DELETE FROM auth.role_permissions WHERE role_id = @id",
                         connection,
                         transaction))
        {
            deleteCommand.Parameters.Add(Uuid("id", roleId));
            await deleteCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        if (permissionIds.Count > 0)
        {
            await using var insertCommand = new NpgsqlCommand(
                """
                INSERT INTO auth.role_permissions (role_id, permission_id)
                SELECT @roleId, p.id FROM auth.permissions p WHERE p.id = ANY(@permissionIds)
                ON CONFLICT DO NOTHING
                """,
                connection,
                transaction);
            insertCommand.Parameters.Add(Uuid("roleId", roleId));
            insertCommand.Parameters.Add(UuidArray("permissionIds", permissionIds.ToArray()));
            await insertCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<IReadOnlyList<Guid>> ListRolePermissionIdsAsync(
        ProjectResourceNames names,
        Guid roleId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsOwnerAsync(names, cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT permission_id FROM auth.role_permissions WHERE role_id = @id ORDER BY permission_id",
            connection);
        command.Parameters.Add(Uuid("id", roleId));

        var ids = new List<Guid>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            ids.Add(reader.GetGuid(0));
        }

        return ids;
    }

    public async Task<AuthSettingsModel> GetSettingsAsync(
        ProjectResourceNames names,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsOwnerAsync(names, cancellationToken);
        await using var command = new NpgsqlCommand(SettingsSelect, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? ReadSettings(reader)
            : throw new InvalidOperationException("auth.settings row is missing.");
    }

    public async Task<AuthSettingsModel> UpdateSettingsAsync(
        ProjectResourceNames names,
        AuthSettingsUpdate update,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsOwnerAsync(names, cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            UPDATE auth.settings SET
                allow_signups = COALESCE(@allowSignups, allow_signups),
                require_email_confirmation = COALESCE(@requireEmailConfirmation, require_email_confirmation),
                password_min_length = COALESCE(@passwordMinLength, password_min_length),
                access_token_lifetime_minutes = COALESCE(@accessTokenLifetimeMinutes, access_token_lifetime_minutes),
                refresh_token_lifetime_days = COALESCE(@refreshTokenLifetimeDays, refresh_token_lifetime_days),
                site_url = CASE WHEN @siteUrl = '' THEN NULL ELSE COALESCE(@siteUrl, site_url) END,
                redirect_urls = CASE WHEN @redirectUrlsProvided THEN @redirectUrls ELSE redirect_urls END,
                updated_at = now()
            WHERE id = 1
            RETURNING allow_signups, require_email_confirmation, password_min_length,
                      access_token_lifetime_minutes, refresh_token_lifetime_days,
                      site_url, redirect_urls, updated_at
            """,
            connection);
        command.Parameters.Add(Bool("allowSignups", update.AllowSignups));
        command.Parameters.Add(Bool("requireEmailConfirmation", update.RequireEmailConfirmation));
        command.Parameters.Add(Int("passwordMinLength", update.PasswordMinLength));
        command.Parameters.Add(Int("accessTokenLifetimeMinutes", update.AccessTokenLifetimeMinutes));
        command.Parameters.Add(Int("refreshTokenLifetimeDays", update.RefreshTokenLifetimeDays));
        command.Parameters.Add(Text("siteUrl", update.SiteUrl));
        command.Parameters.Add(Bool("redirectUrlsProvided", update.RedirectUrls is not null));
        command.Parameters.Add(TextArray(
            "redirectUrls",
            update.RedirectUrls?.ToArray() ?? []));

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? ReadSettings(reader)
            : throw new InvalidOperationException("auth.settings row is missing.");
    }

    public async Task<AuthAuditPage> ListAuditAsync(
        ProjectResourceNames names,
        string? action,
        Guid? userId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsOwnerAsync(names, cancellationToken);

        const string filter = """
            WHERE (@action IS NULL OR a.action = @action)
              AND (@userId IS NULL OR a.user_id = @userId)
            """;

        int total;
        await using (var countCommand = new NpgsqlCommand(
                         $"SELECT count(*) FROM auth.audit_events a {filter}", connection))
        {
            countCommand.Parameters.Add(Text("action", action));
            countCommand.Parameters.Add(Uuid("userId", userId));
            total = Convert.ToInt32(await countCommand.ExecuteScalarAsync(cancellationToken));
        }

        var items = new List<AuthAuditItem>();
        await using (var command = new NpgsqlCommand(
                         $"""
                          SELECT a.id, a.user_id, u.email, a.action, a.details, a.created_at
                          FROM auth.audit_events a
                          LEFT JOIN auth.users u ON u.id = a.user_id
                          {filter}
                          ORDER BY a.created_at DESC
                          LIMIT @limit OFFSET @offset
                          """,
                         connection))
        {
            command.Parameters.Add(Text("action", action));
            command.Parameters.Add(Uuid("userId", userId));
            command.Parameters.AddWithValue("limit", pageSize);
            command.Parameters.AddWithValue("offset", (page - 1) * pageSize);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                items.Add(new AuthAuditItem(
                    reader.GetGuid(0),
                    reader.IsDBNull(1) ? null : reader.GetGuid(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetString(4),
                    reader.GetDateTime(5)));
            }
        }

        return new AuthAuditPage(items, page, pageSize, total);
    }

    public async Task WriteAuditAsync(
        ProjectResourceNames names,
        Guid? userId,
        string action,
        string? details,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsOwnerAsync(names, cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO auth.audit_events (user_id, action, details)
            VALUES ((SELECT id FROM auth.users WHERE id = @userId), @action, @details)
            """,
            connection);
        command.Parameters.Add(Uuid("userId", userId));
        command.Parameters.Add(Text("action", action));
        command.Parameters.Add(Text("details", details));

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private const string RoleSelect = """
        SELECT r.id, r.name, r.description, r.created_at,
               (SELECT count(*) FROM auth.user_roles ur WHERE ur.role_id = r.id)::int AS user_count,
               (SELECT count(*) FROM auth.role_permissions rp WHERE rp.role_id = r.id)::int AS permission_count
        FROM auth.roles r
        """;

    private const string SettingsSelect = """
        SELECT allow_signups, require_email_confirmation, password_min_length,
               access_token_lifetime_minutes, refresh_token_lifetime_days,
               site_url, redirect_urls, updated_at
        FROM auth.settings WHERE id = 1
        """;

    private async Task<NpgsqlConnection> OpenAsOwnerAsync(
        ProjectResourceNames names,
        CancellationToken cancellationToken)
    {
        var connection = await connectionFactory.OpenAsync(names.DatabaseName, cancellationToken);
        await using (var command = new NpgsqlCommand($"SET ROLE {Quote(names.OwnerRole)}", connection))
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        return connection;
    }

    private static async Task InsertUserRolesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid userId,
        IReadOnlyList<Guid> roleIds,
        CancellationToken cancellationToken)
    {
        if (roleIds.Count == 0)
        {
            return;
        }

        await using var command = new NpgsqlCommand(
            """
            INSERT INTO auth.user_roles (user_id, role_id)
            SELECT @userId, r.id FROM auth.roles r WHERE r.id = ANY(@roleIds)
            ON CONFLICT DO NOTHING
            """,
            connection,
            transaction);
        command.Parameters.Add(Uuid("userId", userId));
        command.Parameters.Add(UuidArray("roleIds", roleIds.ToArray()));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static void AddUserFilterParameters(
        NpgsqlCommand command,
        string? search,
        string? pattern,
        string? status)
    {
        command.Parameters.Add(Text("search", search));
        command.Parameters.Add(Text("pattern", pattern));
        command.Parameters.Add(Text("status", status));
    }

    private static AuthUserListItem ReadUser(NpgsqlDataReader reader) => new(
        reader.GetGuid(0),
        reader.GetString(1),
        reader.IsDBNull(2) ? null : reader.GetString(2),
        reader.IsDBNull(3) ? null : reader.GetString(3),
        reader.GetFieldValue<string[]>(4),
        reader.GetFieldValue<Guid[]>(5),
        reader.GetFieldValue<string[]>(6),
        reader.IsDBNull(7) ? null : reader.GetDateTime(7),
        reader.IsDBNull(8) ? null : reader.GetDateTime(8),
        reader.IsDBNull(9) ? null : reader.GetDateTime(9),
        reader.IsDBNull(10) ? null : reader.GetDateTime(10),
        reader.GetDateTime(11));

    private static AuthRoleItem ReadRole(NpgsqlDataReader reader) => new(
        reader.GetGuid(0),
        reader.GetString(1),
        reader.IsDBNull(2) ? null : reader.GetString(2),
        reader.GetDateTime(3),
        reader.GetInt32(4),
        reader.GetInt32(5));

    private static AuthPermissionItem ReadPermission(NpgsqlDataReader reader) => new(
        reader.GetGuid(0),
        reader.GetString(1),
        reader.GetString(2),
        reader.GetString(3),
        reader.IsDBNull(4) ? null : reader.GetString(4),
        reader.GetDateTime(5));

    private static AuthSettingsModel ReadSettings(NpgsqlDataReader reader) => new(
        reader.GetBoolean(0),
        reader.GetBoolean(1),
        reader.GetInt32(2),
        reader.GetInt32(3),
        reader.GetInt32(4),
        reader.IsDBNull(5) ? null : reader.GetString(5),
        reader.IsDBNull(6) ? [] : reader.GetFieldValue<string[]>(6),
        reader.GetDateTime(7));

    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);

    private static string Quote(string identifier) =>
        $"\"{identifier.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    private static NpgsqlParameter Text(string name, string? value) =>
        new(name, NpgsqlDbType.Text) { Value = (object?)value ?? DBNull.Value };

    private static NpgsqlParameter Uuid(string name, Guid? value) =>
        new(name, NpgsqlDbType.Uuid) { Value = (object?)value ?? DBNull.Value };

    private static NpgsqlParameter Bool(string name, bool? value) =>
        new(name, NpgsqlDbType.Boolean) { Value = (object?)value ?? DBNull.Value };

    private static NpgsqlParameter Int(string name, int? value) =>
        new(name, NpgsqlDbType.Integer) { Value = (object?)value ?? DBNull.Value };

    private static NpgsqlParameter UuidArray(string name, Guid[] value) =>
        new(name, NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = value };

    private static NpgsqlParameter TextArray(string name, string[] value) =>
        new(name, NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = value };
}
