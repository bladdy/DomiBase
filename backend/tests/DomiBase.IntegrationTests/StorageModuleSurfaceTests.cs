using System.Net;
using DomiBase.Application.Configuration;

namespace DomiBase.IntegrationTests;

/// <summary>
/// Storage is gated by DOMIBASE_ENABLE_STORAGE (default off). With the flag off its
/// Control and Runtime routes are not mapped and answer 404; with it on, the control
/// buckets route answers and the runtime route rejects anonymous calls for a missing
/// API key instead of 404ing.
/// </summary>
public class StorageDisabledSurfaceTests(DomiBaseWebApplicationFactory factory)
    : IClassFixture<DomiBaseWebApplicationFactory>
{
    [Fact]
    public async Task StorageControlRoutes_AreNotMapped_WhenFlagIsOff()
    {
        using var admin = factory.CreateAdminClient();

        var response = await admin.GetAsync(
            $"/api/v1/projects/{Guid.NewGuid()}/buckets");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task StorageRuntimeRoutes_AreNotMapped_WhenFlagIsOff()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/storage/v1/bucket/file.txt");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task SlugRoutes_AreNotMapped_WhenFlagIsOff()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/aislamiento-demo/storage/v1/bucket/file.txt");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}

public class StorageEnabledSurfaceTests(StorageEnabledSurfaceTests.Factory factory)
    : IClassFixture<StorageEnabledSurfaceTests.Factory>
{
    [Fact]
    public async Task StorageControlRoutes_AreMapped_WhenFlagIsOn()
    {
        using var admin = factory.CreateAdminClient();

        var response = await admin.GetAsync(
            $"/api/v1/projects/{Guid.NewGuid()}/buckets");

        // Mapped: an unknown project simply has no buckets yet.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task StorageRuntimeRoutes_AreMapped_ButRequireApiKey_WhenFlagIsOn()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/storage/v1/bucket/file.txt");

        // Mapped (not 404) and rejected before touching a project database.
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task SlugRoutes_AreMapped_WhenFlagIsOn()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/no-existe-xyz/storage/v1/bucket/file.txt");

        // Mapped: the handler answers with the canonical envelope for an unknown slug.
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("PROJECT_NOT_FOUND", await response.Content.ReadAsStringAsync());
    }

    public sealed class Factory() : DomiBaseWebApplicationFactory(new Dictionary<string, string?>
    {
        [StorageModule.ConfigurationKey] = "true",
        ["STORAGE_SIGNING_KEY"] = "integration-storage-signing-key-0123456789abcdef"
    })
    {
    }
}
