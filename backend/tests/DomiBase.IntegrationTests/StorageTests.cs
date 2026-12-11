using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace DomiBase.IntegrationTests;

[Collection(StorageCollection.Name)]
public sealed class StorageTests
{
    private readonly StorageFixture _fixture;

    public StorageTests(StorageFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task CreateBucket_ThenList_ReturnsBucket()
    {
        using var admin = _fixture.Factory.CreateAdminClient();
        var bucketName = "test-" + Guid.NewGuid().ToString("N")[..6];

        var create = await admin.PostAsJsonAsync(
            $"/api/v1/projects/{_fixture.ProjectId}/buckets",
            new { name = bucketName, publicAccess = true });

        Assert.Equal(HttpStatusCode.Created, create.StatusCode);

        var listJson = await admin.GetStringAsync(
            $"/api/v1/projects/{_fixture.ProjectId}/buckets");
        using var list = JsonDocument.Parse(listJson);

        Assert.Contains(list.RootElement.EnumerateArray(), item =>
            item.GetProperty("name").GetString() == bucketName);
    }

    [Fact]
    public async Task DuplicateBucketName_ReturnsConflict()
    {
        var bucketName = "dup-" + Guid.NewGuid().ToString("N")[..6];
        using var admin = _fixture.Factory.CreateAdminClient();

        var first = await admin.PostAsJsonAsync(
            $"/api/v1/projects/{_fixture.ProjectId}/buckets",
            new { name = bucketName, publicAccess = true });
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        var second = await admin.PostAsJsonAsync(
            $"/api/v1/projects/{_fixture.ProjectId}/buckets",
            new { name = bucketName, publicAccess = false });
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task Anonymous_Upload_IsForbidden()
    {
        var bucketName = "anon-" + Guid.NewGuid().ToString("N")[..6];
        await _fixture.CreateBucketAsync(bucketName, publicAccess: true);

        using var anon = _fixture.CreateRuntimeClient();
        var response = await anon.PostAsync(
            $"/storage/v1/{bucketName}/file.txt",
            new StringContent("hello", Encoding.UTF8, "text/plain"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task AuthenticatedUpload_ThenAnonymousDownload_OnPublicBucket_ReturnsContent()
    {
        var bucketName = "pub-" + Guid.NewGuid().ToString("N")[..6];
        await _fixture.CreateBucketAsync(bucketName, publicAccess: true);
        var token = await _fixture.RegisterUserAsync();
        const string content = "contenido-publico";

        using var auth = _fixture.CreateAuthenticatedClient(token);
        var upload = await auth.PostAsync(
            $"/storage/v1/{bucketName}/notes/hello.txt",
            new StringContent(content, Encoding.UTF8, "text/plain"));
        Assert.Equal(HttpStatusCode.OK, upload.StatusCode);

        using var anon = _fixture.CreateRuntimeClient();
        var download = await anon.GetAsync($"/storage/v1/{bucketName}/notes/hello.txt");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal(content, await download.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Anonymous_CannotReadPrivateBucket_ButAuthenticatedCan()
    {
        var bucketName = "priv-" + Guid.NewGuid().ToString("N")[..6];
        await _fixture.CreateBucketAsync(bucketName, publicAccess: false);
        var token = await _fixture.RegisterUserAsync();
        const string content = "secreto";

        using var auth = _fixture.CreateAuthenticatedClient(token);
        var upload = await auth.PostAsync(
            $"/storage/v1/{bucketName}/secret.txt",
            new StringContent(content, Encoding.UTF8, "text/plain"));
        Assert.Equal(HttpStatusCode.OK, upload.StatusCode);

        using var anon = _fixture.CreateRuntimeClient();
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await anon.GetAsync($"/storage/v1/{bucketName}/secret.txt")).StatusCode);

        var authDownload = await auth.GetAsync($"/storage/v1/{bucketName}/secret.txt");
        Assert.Equal(HttpStatusCode.OK, authDownload.StatusCode);
        Assert.Equal(content, await authDownload.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task SignedUrl_AllowsDownload_FromPrivateBucket()
    {
        var bucketName = "signed-" + Guid.NewGuid().ToString("N")[..6];
        await _fixture.CreateBucketAsync(bucketName, publicAccess: false);
        var token = await _fixture.RegisterUserAsync();
        const string content = "por-firma";

        using var auth = _fixture.CreateAuthenticatedClient(token);
        var upload = await auth.PostAsync(
            $"/storage/v1/{bucketName}/file.txt",
            new StringContent(content, Encoding.UTF8, "text/plain"));
        Assert.Equal(HttpStatusCode.OK, upload.StatusCode);

        var sign = await auth.PostAsync($"/storage/v1/{bucketName}/signed/file.txt?expiresIn=600", null);
        Assert.Equal(HttpStatusCode.OK, sign.StatusCode);

        using var signJson = JsonDocument.Parse(await sign.Content.ReadAsStringAsync());
        var url = signJson.RootElement.GetProperty("data").GetProperty("url").GetString()!;

        using var anon = _fixture.CreateRuntimeClient();
        var download = await anon.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal(content, await download.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task SignedUrl_WithTamperedSignature_IsRejected()
    {
        var bucketName = "tamper-" + Guid.NewGuid().ToString("N")[..6];
        await _fixture.CreateBucketAsync(bucketName, publicAccess: false);
        var token = await _fixture.RegisterUserAsync();

        using var auth = _fixture.CreateAuthenticatedClient(token);
        await auth.PostAsync(
            $"/storage/v1/{bucketName}/file.txt",
            new StringContent("data", Encoding.UTF8, "text/plain"));
        var sign = await auth.PostAsync($"/storage/v1/{bucketName}/signed/file.txt?expiresIn=600", null);
        using var signJson = JsonDocument.Parse(await sign.Content.ReadAsStringAsync());
        var url = signJson.RootElement.GetProperty("data").GetProperty("url").GetString()!;
        var tampered = url.Replace("signature=", "signature=0");

        using var anon = _fixture.CreateRuntimeClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync(tampered)).StatusCode);
    }

    [Fact]
    public async Task SignedUrl_FromOtherProject_CannotReadThisProject()
    {
        // A URL signed for project A must not authorize access to project B even when the
        // bucket and path names match. The project id is part of the signed payload.
        var bucketName = "isolated-" + Guid.NewGuid().ToString("N")[..6];
        await _fixture.CreateBucketAsync(bucketName, publicAccess: false);
        var token = await _fixture.RegisterUserAsync();

        using var auth = _fixture.CreateAuthenticatedClient(token);
        await auth.PostAsync(
            $"/storage/v1/{bucketName}/file.txt",
            new StringContent("privado", Encoding.UTF8, "text/plain"));
        var sign = await auth.PostAsync($"/storage/v1/{bucketName}/signed/file.txt?expiresIn=600", null);
        using var signJson = JsonDocument.Parse(await sign.Content.ReadAsStringAsync());
        var url = signJson.RootElement.GetProperty("data").GetProperty("url").GetString()!;

        var (otherApiKey, otherProjectId) = await _fixture.CreateSecondProjectAsync();
        try
        {
            using var admin = _fixture.Factory.CreateAdminClient();
            await admin.PostAsJsonAsync(
                $"/api/v1/projects/{otherProjectId}/buckets",
                new { name = bucketName, publicAccess = false });

            using var otherClient = _fixture.Factory.CreateClient();
            otherClient.DefaultRequestHeaders.Add("apikey", otherApiKey);
            Assert.Equal(HttpStatusCode.Unauthorized, (await otherClient.GetAsync(url)).StatusCode);
        }
        finally
        {
            await _fixture.CleanupSecondProjectAsync(otherProjectId);
        }
    }

    [Fact]
    public async Task ListWithPrefix_ReturnsOnlyMatchingObjects()
    {
        var bucketName = "list-" + Guid.NewGuid().ToString("N")[..6];
        await _fixture.CreateBucketAsync(bucketName, publicAccess: true);
        var token = await _fixture.RegisterUserAsync();

        using var auth = _fixture.CreateAuthenticatedClient(token);
        await auth.PostAsync($"/storage/v1/{bucketName}/a/one.txt", new StringContent("1"));
        await auth.PostAsync($"/storage/v1/{bucketName}/b/two.txt", new StringContent("2"));

        using var anon = _fixture.CreateRuntimeClient();
        var listJson = await anon.GetStringAsync($"/storage/v1/{bucketName}?prefix=a/");
        using var list = JsonDocument.Parse(listJson);

        var paths = list.RootElement.GetProperty("data").EnumerateArray()
            .Select(item => item.GetProperty("path").GetString())
            .ToList();
        Assert.Contains("a/one.txt", paths);
        Assert.DoesNotContain("b/two.txt", paths);
    }

    [Fact]
    public async Task Delete_RemovesObject()
    {
        var bucketName = "del-" + Guid.NewGuid().ToString("N")[..6];
        await _fixture.CreateBucketAsync(bucketName, publicAccess: true);
        var token = await _fixture.RegisterUserAsync();

        using var auth = _fixture.CreateAuthenticatedClient(token);
        await auth.PostAsync($"/storage/v1/{bucketName}/file.txt", new StringContent("data"));

        var delete = await auth.DeleteAsync($"/storage/v1/{bucketName}/file.txt");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);

        using var anon = _fixture.CreateRuntimeClient();
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await anon.GetAsync($"/storage/v1/{bucketName}/file.txt")).StatusCode);
    }

    [Fact]
    public async Task PathTraversal_IsRejected()
    {
        var bucketName = "trav-" + Guid.NewGuid().ToString("N")[..6];
        await _fixture.CreateBucketAsync(bucketName, publicAccess: true);
        var token = await _fixture.RegisterUserAsync();

        using var auth = _fixture.CreateAuthenticatedClient(token);
        var response = await auth.PostAsync(
            $"/storage/v1/{bucketName}/../escape.txt",
            new StringContent("bad"));

        Assert.True(response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Move_WithinBucket_PreservesContentAndRemovesSource()
    {
        var bucketName = "move-" + Guid.NewGuid().ToString("N")[..6];
        await _fixture.CreateBucketAsync(bucketName, publicAccess: true);
        var token = await _fixture.RegisterUserAsync();

        using var auth = _fixture.CreateAuthenticatedClient(token);
        await auth.PostAsync(
            $"/storage/v1/{bucketName}/inbox/file.txt",
            new StringContent("contenido-movible", Encoding.UTF8, "text/plain"));

        var move = await auth.PostAsJsonAsync(
            $"/storage/v1/{bucketName}/move",
            new { from = "inbox/file.txt", to = "docs/moved.txt" });
        Assert.Equal(HttpStatusCode.OK, move.StatusCode);
        using var moveJson = JsonDocument.Parse(await move.Content.ReadAsStringAsync());
        Assert.Equal("docs/moved.txt", moveJson.RootElement.GetProperty("data").GetProperty("path").GetString());

        using var anon = _fixture.CreateRuntimeClient();
        var download = await anon.GetAsync($"/storage/v1/{bucketName}/docs/moved.txt");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("contenido-movible", await download.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound,
            (await anon.GetAsync($"/storage/v1/{bucketName}/inbox/file.txt")).StatusCode);
    }

    [Fact]
    public async Task Move_ToExistingDestination_ConflictUnlessOverwrite()
    {
        var bucketName = "dest-" + Guid.NewGuid().ToString("N")[..6];
        await _fixture.CreateBucketAsync(bucketName, publicAccess: true);
        var token = await _fixture.RegisterUserAsync();

        using var auth = _fixture.CreateAuthenticatedClient(token);
        await auth.PostAsync($"/storage/v1/{bucketName}/a.txt", new StringContent("origen"));
        await auth.PostAsync($"/storage/v1/{bucketName}/b.txt", new StringContent("destino"));

        var conflict = await auth.PostAsJsonAsync(
            $"/storage/v1/{bucketName}/move",
            new { from = "a.txt", to = "b.txt" });
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);

        var overwrite = await auth.PostAsJsonAsync(
            $"/storage/v1/{bucketName}/move",
            new { from = "a.txt", to = "b.txt", overwrite = true });
        Assert.Equal(HttpStatusCode.OK, overwrite.StatusCode);

        using var anon = _fixture.CreateRuntimeClient();
        Assert.Equal("origen", await anon.GetStringAsync($"/storage/v1/{bucketName}/b.txt"));
    }

    [Fact]
    public async Task Move_Anonymous_IsForbidden_AndInvalidRequests_AreRejected()
    {
        var bucketName = "guard-" + Guid.NewGuid().ToString("N")[..6];
        await _fixture.CreateBucketAsync(bucketName, publicAccess: true);
        var token = await _fixture.RegisterUserAsync();

        using var auth = _fixture.CreateAuthenticatedClient(token);
        await auth.PostAsync($"/storage/v1/{bucketName}/file.txt", new StringContent("data"));

        using var anon = _fixture.CreateRuntimeClient();
        var forbidden = await anon.PostAsJsonAsync(
            $"/storage/v1/{bucketName}/move",
            new { from = "file.txt", to = "otro.txt" });
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        var missing = await auth.PostAsJsonAsync(
            $"/storage/v1/{bucketName}/move",
            new { from = "no-existe.txt", to = "otro.txt" });
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        var samePath = await auth.PostAsJsonAsync(
            $"/storage/v1/{bucketName}/move",
            new { from = "file.txt", to = "file.txt" });
        Assert.Equal(HttpStatusCode.BadRequest, samePath.StatusCode);

        var traversal = await auth.PostAsJsonAsync(
            $"/storage/v1/{bucketName}/move",
            new { from = "file.txt", to = "../escape.txt" });
        Assert.Equal(HttpStatusCode.BadRequest, traversal.StatusCode);
    }

    [Fact]
    public async Task ControlMove_RoundTrips()
    {
        var bucketName = "cmove-" + Guid.NewGuid().ToString("N")[..6];
        var bucketId = await _fixture.CreateBucketAsync(bucketName, publicAccess: false);
        using var admin = _fixture.Factory.CreateAdminClient();
        var objects = $"/api/v1/projects/{_fixture.ProjectId}/buckets/{bucketId}/objects";

        await admin.PostAsync(
            $"{objects}/inbox/nota.txt",
            new StringContent("desde-control", Encoding.UTF8, "text/plain"));

        var move = await admin.PostAsJsonAsync(
            $"/api/v1/projects/{_fixture.ProjectId}/buckets/{bucketId}/move",
            new { from = "inbox/nota.txt", to = "archivada/nota.txt" });
        Assert.Equal(HttpStatusCode.OK, move.StatusCode);

        var download = await admin.GetAsync($"{objects}/archivada/nota.txt");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("desde-control", await download.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound,
            (await admin.GetAsync($"{objects}/inbox/nota.txt")).StatusCode);
    }

    [Fact]
    public async Task SignedUrl_WithoutApiKey_OpensPrivateBucketObject()
    {
        var bucketName = "open-" + Guid.NewGuid().ToString("N")[..6];
        await _fixture.CreateBucketAsync(bucketName, publicAccess: false);
        var token = await _fixture.RegisterUserAsync();
        const string content = "sin-clave";

        using var auth = _fixture.CreateAuthenticatedClient(token);
        await auth.PostAsync(
            $"/storage/v1/{bucketName}/file.txt",
            new StringContent(content, Encoding.UTF8, "text/plain"));

        var sign = await auth.PostAsync($"/storage/v1/{bucketName}/signed/file.txt?expiresIn=600", null);
        Assert.Equal(HttpStatusCode.OK, sign.StatusCode);
        using var signJson = JsonDocument.Parse(await sign.Content.ReadAsStringAsync());
        var url = signJson.RootElement.GetProperty("data").GetProperty("url").GetString()!;
        Assert.Contains($"project={_fixture.ProjectId:N}", url);

        // No apikey header at all, as when the URL is opened in a browser.
        using var bare = _fixture.Factory.CreateClient();
        var download = await bare.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal(content, await download.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task SignedUrl_WithTamperedProject_IsRejectedWithoutApiKey()
    {
        var bucketName = "fake-" + Guid.NewGuid().ToString("N")[..6];
        await _fixture.CreateBucketAsync(bucketName, publicAccess: false);
        var token = await _fixture.RegisterUserAsync();

        using var auth = _fixture.CreateAuthenticatedClient(token);
        await auth.PostAsync(
            $"/storage/v1/{bucketName}/file.txt",
            new StringContent("data", Encoding.UTF8, "text/plain"));
        var sign = await auth.PostAsync($"/storage/v1/{bucketName}/signed/file.txt?expiresIn=600", null);
        using var signJson = JsonDocument.Parse(await sign.Content.ReadAsStringAsync());
        var url = signJson.RootElement.GetProperty("data").GetProperty("url").GetString()!;
        var tampered = url.Replace(_fixture.ProjectId.ToString("N"), Guid.NewGuid().ToString("N"));

        using var bare = _fixture.Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await bare.GetAsync(tampered)).StatusCode);
    }

    [Fact]
    public async Task PublicSlugDownload_WithoutApiKey_ReturnsPublicObject()
    {
        var bucketName = "slugpub-" + Guid.NewGuid().ToString("N")[..6];
        await _fixture.CreateBucketAsync(bucketName, publicAccess: true);
        var token = await _fixture.RegisterUserAsync();

        using var auth = _fixture.CreateAuthenticatedClient(token);
        await auth.PostAsync(
            $"/storage/v1/{bucketName}/file.txt",
            new StringContent("por-slug", Encoding.UTF8, "text/plain"));

        using var bare = _fixture.Factory.CreateClient();
        var download = await bare.GetAsync($"/{_fixture.Slug}/storage/v1/{bucketName}/file.txt");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("por-slug", await download.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task PrivateSlugDownload_ReturnsNotFound()
    {
        var bucketName = "slugpriv-" + Guid.NewGuid().ToString("N")[..6];
        await _fixture.CreateBucketAsync(bucketName, publicAccess: false);
        var token = await _fixture.RegisterUserAsync();

        using var auth = _fixture.CreateAuthenticatedClient(token);
        await auth.PostAsync(
            $"/storage/v1/{bucketName}/file.txt",
            new StringContent("secreto"));

        using var bare = _fixture.Factory.CreateClient();
        var download = await bare.GetAsync($"/{_fixture.Slug}/storage/v1/{bucketName}/file.txt");
        Assert.Equal(HttpStatusCode.NotFound, download.StatusCode);
    }

    [Fact]
    public async Task SlugDownload_WithUnknownSlug_ReturnsNotFound()
    {
        using var bare = _fixture.Factory.CreateClient();

        var response = await bare.GetAsync("/no-existe-xyz/storage/v1/bucket/file.txt");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task SlugRoute_DoesNotAllowWrites()
    {
        var bucketName = "slugwr-" + Guid.NewGuid().ToString("N")[..6];
        await _fixture.CreateBucketAsync(bucketName, publicAccess: true);

        using var bare = _fixture.Factory.CreateClient();
        var response = await bare.PostAsync(
            $"/{_fixture.Slug}/storage/v1/{bucketName}/file.txt",
            new StringContent("x"));

        Assert.True(
            response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed,
            $"Expected 404/405 but got {(int)response.StatusCode}.");
    }

    [Fact]
    public async Task ControlObjects_UploadListDownloadDelete_RoundTrips()
    {
        var bucketName = "ctrl-" + Guid.NewGuid().ToString("N")[..6];
        var bucketId = await _fixture.CreateBucketAsync(bucketName, publicAccess: false);
        using var admin = _fixture.Factory.CreateAdminClient();
        var objects = $"/api/v1/projects/{_fixture.ProjectId}/buckets/{bucketId}/objects";

        var upload = await admin.PostAsync(
            $"{objects}/notes/hello.txt",
            new StringContent("desde-el-panel", Encoding.UTF8, "text/plain"));
        Assert.Equal(HttpStatusCode.OK, upload.StatusCode);

        using var list = JsonDocument.Parse(await admin.GetStringAsync(objects));
        Assert.Contains(list.RootElement.EnumerateArray(), item =>
            item.GetProperty("path").GetString() == "notes/hello.txt");

        var download = await admin.GetAsync($"{objects}/notes/hello.txt");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("desde-el-panel", await download.Content.ReadAsStringAsync());

        // The sign route lives beside objects/: /buckets/{id}/signed/{*path}.
        var signedUrl = await admin.PostAsync(
            $"/api/v1/projects/{_fixture.ProjectId}/buckets/{bucketId}/signed/notes/hello.txt?expiresIn=600",
            null);
        Assert.Equal(HttpStatusCode.OK, signedUrl.StatusCode);
        using var signedJson = JsonDocument.Parse(await signedUrl.Content.ReadAsStringAsync());
        Assert.Contains("/storage/v1/", signedJson.RootElement.GetProperty("url").GetString());

        Assert.Equal(HttpStatusCode.NoContent,
            (await admin.DeleteAsync($"{objects}/notes/hello.txt")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await admin.GetAsync($"{objects}/notes/hello.txt")).StatusCode);
    }

    [Fact]
    public async Task ControlObjects_BucketFromAnotherProject_IsNotFound()
    {
        var bucketName = "iso-" + Guid.NewGuid().ToString("N")[..6];
        var (otherApiKey, otherProjectId) = await _fixture.CreateSecondProjectAsync();
        _ = otherApiKey;
        try
        {
            var bucketId = await _fixture.CreateBucketAsync(bucketName, publicAccess: true);
            using var admin = _fixture.Factory.CreateAdminClient();

            var response = await admin.GetAsync(
                $"/api/v1/projects/{otherProjectId}/buckets/{bucketId}/objects/missing.txt");

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
        finally
        {
            await _fixture.CleanupSecondProjectAsync(otherProjectId);
        }
    }
}
