using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace DomiBase.IntegrationTests;

/// <summary>
/// Exercises the Control Plane authentication administration endpoints against a real
/// project database. Every route lives under <c>/api/v1</c> and must be protected by the
/// administrative middleware.
/// </summary>
[Collection(AuthRepositoryCollection.Name)]
public sealed class AuthAdminEndpointsTests(AuthRepositoryFixture fixture)
{
    [Fact]
    public async Task UserLifecycle_CreateUpdatePasswordDelete()
    {
        using var admin = fixture.Factory.CreateAdminClient();
        var email = UniqueEmail();
        const string password = "initial-password-123";

        var create = await admin.PostAsJsonAsync(
            $"/api/v1/projects/{fixture.ProjectId}/auth/users",
            new
            {
                email,
                password,
                displayName = "Ada Lovelace",
                phone = "+34 600 000 000",
                emailConfirmed = true
            });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);

        using var created = JsonDocument.Parse(await create.Content.ReadAsStringAsync());
        var userId = created.RootElement.GetProperty("id").GetGuid();
        Assert.Equal(email, created.RootElement.GetProperty("email").GetString());
        Assert.Equal("Ada Lovelace", created.RootElement.GetProperty("displayName").GetString());
        Assert.False(created.RootElement.GetProperty("emailVerifiedAt").ValueKind is JsonValueKind.Null);

        var list = await admin.GetAsync(
            $"/api/v1/projects/{fixture.ProjectId}/auth/users?search={Uri.EscapeDataString(email)}");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Contains(userId.ToString(), await list.Content.ReadAsStringAsync());

        var single = await admin.GetAsync(
            $"/api/v1/projects/{fixture.ProjectId}/auth/users/{userId}");
        Assert.Equal(HttpStatusCode.OK, single.StatusCode);

        var update = await admin.PatchAsJsonAsync(
            $"/api/v1/projects/{fixture.ProjectId}/auth/users/{userId}",
            new { displayName = "Ada King", disabled = true });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        using (var updated = JsonDocument.Parse(await update.Content.ReadAsStringAsync()))
        {
            Assert.Equal("Ada King", updated.RootElement.GetProperty("displayName").GetString());
            Assert.Equal(JsonValueKind.String, updated.RootElement.GetProperty("disabledAt").ValueKind);
        }

        // The runtime login must honour the new password set from the panel.
        const string newPassword = "changed-password-456";
        var setPassword = await admin.PutAsJsonAsync(
            $"/api/v1/projects/{fixture.ProjectId}/auth/users/{userId}/password",
            new { password = newPassword });
        Assert.Equal(HttpStatusCode.NoContent, setPassword.StatusCode);

        // A disabled user cannot sign in; re-enable it before checking the new password.
        var enable = await admin.PatchAsJsonAsync(
            $"/api/v1/projects/{fixture.ProjectId}/auth/users/{userId}",
            new { disabled = false });
        Assert.Equal(HttpStatusCode.OK, enable.StatusCode);

        var login = await RuntimePostAsync("/auth/v1/login", new { email, password = newPassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        // A successful runtime login stamps the last access shown in the panel.
        var afterLogin = await admin.GetAsync(
            $"/api/v1/projects/{fixture.ProjectId}/auth/users/{userId}");
        Assert.Equal(HttpStatusCode.OK, afterLogin.StatusCode);
        using (var afterLoginJson = JsonDocument.Parse(await afterLogin.Content.ReadAsStringAsync()))
        {
            Assert.NotEqual(
                JsonValueKind.Null,
                afterLoginJson.RootElement.GetProperty("lastSignInAt").ValueKind);
        }

        var delete = await admin.DeleteAsync(
            $"/api/v1/projects/{fixture.ProjectId}/auth/users/{userId}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);

        var missing = await admin.GetAsync(
            $"/api/v1/projects/{fixture.ProjectId}/auth/users/{userId}");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task RolesAndPermissions_AssignToUser()
    {
        using var admin = fixture.Factory.CreateAdminClient();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var email = UniqueEmail();

        var roleResponse = await admin.PostAsJsonAsync(
            $"/api/v1/projects/{fixture.ProjectId}/auth/roles",
            new { name = "editor-" + suffix, description = "Can edit content" });
        Assert.Equal(HttpStatusCode.Created, roleResponse.StatusCode);
        using var roleJson = JsonDocument.Parse(await roleResponse.Content.ReadAsStringAsync());
        var roleId = roleJson.RootElement.GetProperty("id").GetGuid();

        var permissionResponse = await admin.PostAsJsonAsync(
            $"/api/v1/projects/{fixture.ProjectId}/auth/permissions",
            new { name = "posts.write." + suffix, resource = "posts", action = "write" });
        Assert.Equal(HttpStatusCode.Created, permissionResponse.StatusCode);
        using var permissionJson = JsonDocument.Parse(await permissionResponse.Content.ReadAsStringAsync());
        var permissionId = permissionJson.RootElement.GetProperty("id").GetGuid();

        var setPermissions = await admin.PutAsJsonAsync(
            $"/api/v1/projects/{fixture.ProjectId}/auth/roles/{roleId}/permissions",
            new { permissionIds = new[] { permissionId } });
        Assert.Equal(HttpStatusCode.NoContent, setPermissions.StatusCode);

        var rolePermissions = await admin.GetAsync(
            $"/api/v1/projects/{fixture.ProjectId}/auth/roles/{roleId}/permissions");
        Assert.Equal(HttpStatusCode.OK, rolePermissions.StatusCode);
        Assert.Contains(permissionId.ToString(), await rolePermissions.Content.ReadAsStringAsync());

        var userResponse = await admin.PostAsJsonAsync(
            $"/api/v1/projects/{fixture.ProjectId}/auth/users",
            new
            {
                email,
                password = "role-password-123",
                roleIds = new[] { roleId }
            });
        Assert.Equal(HttpStatusCode.Created, userResponse.StatusCode);
        using var userJson = JsonDocument.Parse(await userResponse.Content.ReadAsStringAsync());
        var userId = userJson.RootElement.GetProperty("id").GetGuid();
        Assert.Contains("editor-" + suffix, userJson.RootElement.GetProperty("roleNames").GetRawText());

        var roles = await admin.GetAsync($"/api/v1/projects/{fixture.ProjectId}/auth/roles");
        Assert.Equal(HttpStatusCode.OK, roles.StatusCode);
        Assert.Contains(roleId.ToString(), await roles.Content.ReadAsStringAsync());

        var permissions = await admin.GetAsync(
            $"/api/v1/projects/{fixture.ProjectId}/auth/permissions");
        Assert.Equal(HttpStatusCode.OK, permissions.StatusCode);
        Assert.Contains(permissionId.ToString(), await permissions.Content.ReadAsStringAsync());

        // Cleanup: the user first, then the role and the permission.
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await admin.DeleteAsync($"/api/v1/projects/{fixture.ProjectId}/auth/users/{userId}")).StatusCode);
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await admin.DeleteAsync($"/api/v1/projects/{fixture.ProjectId}/auth/roles/{roleId}")).StatusCode);
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await admin.DeleteAsync($"/api/v1/projects/{fixture.ProjectId}/auth/permissions/{permissionId}")).StatusCode);
    }

    [Fact]
    public async Task Sessions_ListAndRevoke()
    {
        using var admin = fixture.Factory.CreateAdminClient();
        var email = UniqueEmail();
        var register = await RuntimePostAsync(
            "/auth/v1/register",
            new { email, password = "session-password-123" });
        Assert.Equal(HttpStatusCode.OK, register.StatusCode);

        using var sessionJson = JsonDocument.Parse(await register.Content.ReadAsStringAsync());
        var user = sessionJson.RootElement.GetProperty("data").GetProperty("user");
        var userId = user.GetProperty("id").GetGuid();

        var sessions = await admin.GetAsync(
            $"/api/v1/projects/{fixture.ProjectId}/auth/sessions?userId={userId}");
        Assert.Equal(HttpStatusCode.OK, sessions.StatusCode);
        using var sessionsJson = JsonDocument.Parse(await sessions.Content.ReadAsStringAsync());
        var items = sessionsJson.RootElement.GetProperty("items");
        Assert.True(items.GetArrayLength() >= 1);
        var sessionId = items[0].GetProperty("id").GetGuid();

        var revoke = await admin.DeleteAsync(
            $"/api/v1/projects/{fixture.ProjectId}/auth/sessions/{sessionId}");
        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);

        var afterRevoke = await admin.GetAsync(
            $"/api/v1/projects/{fixture.ProjectId}/auth/sessions?userId={userId}");
        using (var afterRevokeJson = JsonDocument.Parse(await afterRevoke.Content.ReadAsStringAsync()))
        {
            var revokedItem = afterRevokeJson.RootElement.GetProperty("items").EnumerateArray()
                .First(item => item.GetProperty("id").GetGuid() == sessionId);
            Assert.NotEqual(JsonValueKind.Null, revokedItem.GetProperty("revokedAt").ValueKind);
        }

        var revokeAll = await admin.DeleteAsync(
            $"/api/v1/projects/{fixture.ProjectId}/auth/users/{userId}/sessions");
        Assert.Equal(HttpStatusCode.OK, revokeAll.StatusCode);

        Assert.Equal(
            HttpStatusCode.NoContent,
            (await admin.DeleteAsync($"/api/v1/projects/{fixture.ProjectId}/auth/users/{userId}")).StatusCode);
    }

    [Fact]
    public async Task Settings_ReadAndUpdate_AndAuditTrail()
    {
        using var admin = fixture.Factory.CreateAdminClient();

        var settings = await admin.GetAsync(
            $"/api/v1/projects/{fixture.ProjectId}/auth/settings");
        Assert.Equal(HttpStatusCode.OK, settings.StatusCode);
        using var settingsJson = JsonDocument.Parse(await settings.Content.ReadAsStringAsync());
        Assert.True(settingsJson.RootElement.TryGetProperty("allowSignups", out _));

        var update = await admin.PatchAsJsonAsync(
            $"/api/v1/projects/{fixture.ProjectId}/auth/settings",
            new
            {
                allowSignups = false,
                passwordMinLength = 10,
                refreshTokenLifetimeDays = 14,
                redirectUrls = new[] { "http://localhost:4321", "/auth/callback" }
            });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        using (var updated = JsonDocument.Parse(await update.Content.ReadAsStringAsync()))
        {
            Assert.False(updated.RootElement.GetProperty("allowSignups").GetBoolean());
            Assert.Equal(10, updated.RootElement.GetProperty("passwordMinLength").GetInt32());
            Assert.Equal(14, updated.RootElement.GetProperty("refreshTokenLifetimeDays").GetInt32());
            Assert.Equal(2, updated.RootElement.GetProperty("redirectUrls").GetArrayLength());
        }

        var invalid = await admin.PatchAsJsonAsync(
            $"/api/v1/projects/{fixture.ProjectId}/auth/settings",
            new { passwordMinLength = 3 });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        // Restore defaults so the shared fixture keeps a predictable state.
        var restore = await admin.PatchAsJsonAsync(
            $"/api/v1/projects/{fixture.ProjectId}/auth/settings",
            new
            {
                allowSignups = true,
                passwordMinLength = 8,
                refreshTokenLifetimeDays = 7,
                redirectUrls = Array.Empty<string>()
            });
        Assert.Equal(HttpStatusCode.OK, restore.StatusCode);

        var audit = await admin.GetAsync(
            $"/api/v1/projects/{fixture.ProjectId}/auth/audit?action=admin.settings_updated");
        Assert.Equal(HttpStatusCode.OK, audit.StatusCode);
        Assert.Contains("admin.settings_updated", await audit.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task AdminAuthRoutes_RequireAdminAuthentication()
    {
        var client = fixture.Factory.CreateClient();
        var response = await client.GetAsync(
            $"/api/v1/projects/{fixture.ProjectId}/auth/users");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private async Task<HttpResponseMessage> RuntimePostAsync(string path, object body)
    {
        var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Add("apikey", fixture.ApiKey);
        return await client.PostAsJsonAsync(path, body);
    }

    private static string UniqueEmail() => $"admin-{Guid.NewGuid():N}@example.com";
}
