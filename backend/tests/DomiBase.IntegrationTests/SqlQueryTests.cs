using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DomiBase.Domain.Projects;
using Npgsql;

namespace DomiBase.IntegrationTests;

/// <summary>
/// Real PostgreSQL verification of the administrative SQL console: DDL/DML/SELECT execution,
/// row caps, timeout, safe errors and audit trail. Each test owns its project.
/// </summary>
public sealed class SqlQueryTests(DomiBaseWebApplicationFactory factory)
    : IClassFixture<DomiBaseWebApplicationFactory>
{
    [Fact]
    public async Task Query_ReturnsTypedColumnsAndJsonRows()
    {
        await using var project = await CreateProjectAsync();
        using var admin = factory.CreateAdminClient();

        await ExecuteOkAsync(admin, project.Id, "CREATE TABLE public.sql_items (id int4 PRIMARY KEY, nombre text NOT NULL)");
        await ExecuteOkAsync(admin, project.Id, "INSERT INTO public.sql_items (id, nombre) VALUES (1, 'alfa'), (2, 'beta')");

        var response = await ExecuteAsync(admin, project.Id, "SELECT id, nombre FROM sql_items ORDER BY id");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;
        Assert.Equal(2, root.GetProperty("rowCount").GetInt32());
        Assert.False(root.GetProperty("truncated").GetBoolean());
        Assert.True(root.GetProperty("durationMs").GetInt64() >= 0);
        Assert.Equal("id", root.GetProperty("columns")[0].GetString());
        Assert.Equal("nombre", root.GetProperty("columns")[1].GetString());
        Assert.Equal(1, root.GetProperty("rows")[0].GetProperty("id").GetInt32());
        Assert.Equal("alfa", root.GetProperty("rows")[0].GetProperty("nombre").GetString());
    }

    [Fact]
    public async Task DdlAndDml_StatementsExecute()
    {
        await using var project = await CreateProjectAsync();
        using var admin = factory.CreateAdminClient();

        var create = await ExecuteAsync(admin, project.Id, "CREATE TABLE public.clientes (id serial PRIMARY KEY, nombre text NOT NULL)");
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);

        var alter = await ExecuteAsync(admin, project.Id, "ALTER TABLE public.clientes ADD COLUMN activo boolean NOT NULL DEFAULT true");
        Assert.Equal(HttpStatusCode.OK, alter.StatusCode);

        var insert = await ExecuteAsync(admin, project.Id, "INSERT INTO public.clientes (nombre) VALUES ('Ana') RETURNING id, nombre, activo");
        Assert.Equal(HttpStatusCode.OK, insert.StatusCode);
        using (var insertJson = JsonDocument.Parse(await insert.Content.ReadAsStringAsync()))
        {
            Assert.Equal(1, insertJson.RootElement.GetProperty("rowCount").GetInt32());
            Assert.Equal("Ana", insertJson.RootElement.GetProperty("rows")[0].GetProperty("nombre").GetString());
            Assert.True(insertJson.RootElement.GetProperty("rows")[0].GetProperty("activo").GetBoolean());
        }

        var update = await ExecuteAsync(admin, project.Id, "UPDATE public.clientes SET nombre = 'Ana Maria' WHERE nombre = 'Ana'");
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        using (var updateJson = JsonDocument.Parse(await update.Content.ReadAsStringAsync()))
        {
            Assert.Equal(1, updateJson.RootElement.GetProperty("rowCount").GetInt32());
            Assert.Empty(updateJson.RootElement.GetProperty("columns").EnumerateArray());
        }

        var select = await ExecuteAsync(admin, project.Id, "SELECT nombre, activo FROM public.clientes");
        using var selectJson = JsonDocument.Parse(await select.Content.ReadAsStringAsync());
        Assert.Equal("Ana Maria", selectJson.RootElement.GetProperty("rows")[0].GetProperty("nombre").GetString());
    }

    [Fact]
    public async Task Query_RespectsRowCapAndReportsTruncation()
    {
        await using var project = await CreateProjectAsync();
        using var admin = factory.CreateAdminClient();

        await ExecuteOkAsync(admin, project.Id, "CREATE TABLE public.sql_items (id int4 PRIMARY KEY, nombre text NOT NULL)");
        await ExecuteOkAsync(admin, project.Id, "INSERT INTO public.sql_items (id, nombre) VALUES (1,'alfa'),(2,'beta')");

        var response = await ExecuteAsync(admin, project.Id, "SELECT id FROM sql_items ORDER BY id", maxRows: 1);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(1, json.RootElement.GetProperty("rowCount").GetInt32());
        Assert.True(json.RootElement.GetProperty("truncated").GetBoolean());
    }

    [Theory]
    [InlineData("SELECT 1; DROP TABLE sql_items")]
    [InlineData("SELECT set_config('search_path', 'pg_catalog', false)")]
    [InlineData("COPY sql_items TO STDOUT")]
    public async Task DangerousStatement_IsRejected(string sql)
    {
        await using var project = await CreateProjectAsync();
        using var admin = factory.CreateAdminClient();
        await ExecuteOkAsync(admin, project.Id, "CREATE TABLE public.sql_items (id int4 PRIMARY KEY, nombre text NOT NULL)");

        var response = await ExecuteAsync(admin, project.Id, sql);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("VALIDATION_ERROR", await ReadErrorCodeAsync(response));
    }

    [Fact]
    public async Task UnknownTable_ReturnsSafeValidationError()
    {
        await using var project = await CreateProjectAsync();
        using var admin = factory.CreateAdminClient();

        var response = await ExecuteAsync(admin, project.Id, "SELECT * FROM tabla_inexistente");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("VALIDATION_ERROR", await ReadErrorCodeAsync(response));
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Npgsql", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SELECT * FROM tabla_inexistente", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SlowQuery_IsCancelledByStatementTimeout()
    {
        await using var project = await CreateProjectAsync();
        using var admin = factory.CreateAdminClient();

        var response = await ExecuteAsync(admin, project.Id, "SELECT pg_sleep(3)", timeoutMs: 250);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("CONFLICT", await ReadErrorCodeAsync(response));
    }

    [Fact]
    public async Task Query_IsAuditedWithoutSqlOrSecrets()
    {
        await using var project = await CreateProjectAsync();
        using var admin = factory.CreateAdminClient();
        await ExecuteOkAsync(admin, project.Id, "CREATE TABLE public.sql_items (id int4 PRIMARY KEY, nombre text NOT NULL)");
        await ExecuteOkAsync(admin, project.Id, "INSERT INTO public.sql_items (id, nombre) VALUES (1, 'alfa')");

        Assert.Equal(HttpStatusCode.OK, (await ExecuteAsync(admin, project.Id, "SELECT id FROM sql_items WHERE id = 1")).StatusCode);

        await using var control = new NpgsqlConnection(factory.ControlConnectionString);
        await control.OpenAsync();
        await using var command = new NpgsqlCommand(
            """
            SELECT details::text
            FROM audit_entries
            WHERE target_id = @id AND action = 'sql.execute'
            ORDER BY occurred_at DESC
            LIMIT 1
            """,
            control);
        command.Parameters.AddWithValue("id", project.Id.ToString());
        var details = (string)(await command.ExecuteScalarAsync())!;

        Assert.Contains("rowCount", details, StringComparison.Ordinal);
        Assert.Contains("sqlFingerprint", details, StringComparison.Ordinal);
        Assert.DoesNotContain("sql_items", details, StringComparison.Ordinal);
        Assert.DoesNotContain("SELECT", details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Query_IsScopedToTheRequestedProject()
    {
        await using var own = await CreateProjectAsync();
        await using var other = await CreateProjectAsync();
        using var admin = factory.CreateAdminClient();
        await ExecuteOkAsync(admin, other.Id, "CREATE TABLE public.sql_items (id int4 PRIMARY KEY)");

        var response = await ExecuteAsync(admin, own.Id, "SELECT id FROM sql_items");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("VALIDATION_ERROR", await ReadErrorCodeAsync(response));
    }

    private async Task<TestProject> CreateProjectAsync()
    {
        var slug = "sql-" + Guid.NewGuid().ToString("N")[..8];
        using var admin = factory.CreateAdminClient();
        var response = await admin.PostAsJsonAsync("/api/v1/projects", new { slug, name = "SQL editor test" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var id = json.RootElement.GetProperty("id").GetGuid();
        return new TestProject(factory, id, slug);
    }

    private static async Task ExecuteOkAsync(HttpClient admin, Guid projectId, string sql)
    {
        var response = await ExecuteAsync(admin, projectId, sql);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    private static Task<HttpResponseMessage> ExecuteAsync(HttpClient admin, Guid projectId, string sql, int? maxRows = null, int? timeoutMs = null) =>
        admin.PostAsJsonAsync($"/api/v1/projects/{projectId}/sql/query", new { sql, maxRows, timeoutMs });

    private static async Task<string?> ReadErrorCodeAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("error").GetProperty("code").GetString();
    }

    private sealed class TestProject(DomiBaseWebApplicationFactory factory, Guid id, string slug) : IAsyncDisposable
    {
        public Guid Id { get; } = id;
        public ValueTask DisposeAsync() => new(new ProjectCleanup(factory.ProvisioningConnectionString, factory.ControlConnectionString).DropProjectAsync(slug, Id));
    }
}
