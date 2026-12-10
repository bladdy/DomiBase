using System.Net;
using System.Net.Http.Json;

namespace DomiBase.IntegrationTests;

/// <summary>
/// Verifies that retired capabilities are not part of the default host surface. With
/// <c>DOMIBASE_ENABLE_LEGACY_MODULES</c> disabled, their routes are not mapped at all,
/// so they answer <c>404</c> instead of leaking that the capability exists.
/// </summary>
public class LegacySurfaceTests(DomiBaseWebApplicationFactory factory)
    : IClassFixture<DomiBaseWebApplicationFactory>
{
    [Theory]
    [InlineData("GET", "/storage/v1/bucket/file.txt")]
    [InlineData("POST", "/functions/v1/anything")]
    [InlineData("POST", "/realtime/v1/negotiate")]
    public async Task RetiredRuntimeRoutes_AreNotMapped(string method, string path)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "POST")
        {
            request.Content = JsonContent.Create(new { });
        }

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("GET", "/api/v1/audit")]
    [InlineData("GET", "/api/v1/projects/11111111-1111-1111-1111-111111111111/extensions")]
    public async Task RetiredControlRoutes_AreNotMapped(string method, string path)
    {
        using var client = factory.CreateAdminClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "POST")
        {
            request.Content = JsonContent.Create(new { sql = "SELECT 1" });
        }

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task AuthRuntimeRoutes_AreMapped_ButRequireApiKey()
    {
        using var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/auth/v1/register",
            new { email = "someone@example.com", password = "password-123" });

        // Mapped (not 404) and rejected before touching a project database.
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task SupportedControlRoutes_AreStillMapped()
    {
        using var client = factory.CreateAdminClient();

        var response = await client.GetAsync("/api/v1/projects");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("GET", "/api/v1/projects/11111111-1111-1111-1111-111111111111/migrations")]
    [InlineData("GET", "/api/v1/projects/11111111-1111-1111-1111-111111111111/backups")]
    [InlineData("POST", "/api/v1/projects/11111111-1111-1111-1111-111111111111/sql/query")]
    public async Task AdvancedControlRoutes_AreMapped_EvenWithLegacyDisabled(string method, string path)
    {
        using var client = factory.CreateAdminClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "POST")
        {
            request.Content = JsonContent.Create(new { sql = "select 1" });
        }

        using var response = await client.SendAsync(request);

        // The project does not exist, but the handler answers with the Control Plane error
        // envelope. An unmapped route would return an empty body instead.
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("NOT_FOUND", body, StringComparison.Ordinal);
    }
}
