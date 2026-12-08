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
    [InlineData("POST", "/auth/v1/register")]
    [InlineData("POST", "/auth/v1/login")]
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
    public async Task SupportedControlRoutes_AreStillMapped()
    {
        using var client = factory.CreateAdminClient();

        var response = await client.GetAsync("/api/v1/projects");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
