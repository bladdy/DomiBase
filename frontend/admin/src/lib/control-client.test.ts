import { describe, expect, it, vi } from "vitest";
import { ControlApiError, ControlClient, type AuditQuery, type FetchLike } from "./control-client";

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" }
  });
}

function fetchSpy(response: Response): { fetchImpl: FetchLike; spy: ReturnType<typeof vi.fn> } {
  const spy = vi.fn().mockResolvedValue(response);
  return { fetchImpl: spy as unknown as FetchLike, spy };
}

const backup = {
  id: "22222222-2222-7222-8222-222222222222",
  projectId: "11111111-1111-1111-1111-111111111111",
  format: "custom",
  sizeBytes: 4096,
  sha256: "abc123def456",
  createdAt: "2026-11-17T12:00:00Z"
};

const project = {
  id: "11111111-1111-1111-1111-111111111111",
  slug: "paneles-solares",
  name: "Paneles Solares",
  status: "Ready",
  databaseName: "domibase_paneles_solares",
  failureReason: null,
  createdAt: "2026-11-17T10:00:00Z",
  updatedAt: "2026-11-17T10:01:00Z",
  rateLimitPermits: null,
  rateLimitWindowSeconds: null,
  effectiveRateLimitPermits: 300,
  effectiveRateLimitWindowSeconds: 60
};

describe("ControlClient", () => {
  it("sends the admin token as a header on every request", async () => {
    const { fetchImpl, spy } = fetchSpy(jsonResponse([project]));
    const client = new ControlClient({ token: "secret-token", fetch: fetchImpl });

    await expect(client.listProjects()).resolves.toEqual([project]);
    expect(spy).toHaveBeenCalledWith(
      "/api/v1/projects",
      expect.objectContaining({ headers: expect.any(Headers) })
    );
    const headers = spy.mock.calls[0]?.[1]?.headers as Headers;
    expect(headers.get("X-DomiBase-Admin-Token")).toBe("secret-token");
  });

  it("never sends a request when no session token is present", async () => {
    const { fetchImpl, spy } = fetchSpy(jsonResponse([]));
    const client = new ControlClient({ fetch: fetchImpl });

    await expect(client.listProjects()).rejects.toMatchObject({
      name: "ControlApiError",
      code: "NO_SESSION",
      status: 401
    });
    expect(spy).not.toHaveBeenCalled();
  });

  it("surfaces the canonical error envelope", async () => {
    const { fetchImpl } = fetchSpy(
      jsonResponse(
        { error: { code: "VALIDATION_FAILED", message: "Slug inválido", hint: "Usa kebab-case" } },
        400
      )
    );
    const client = new ControlClient({ token: "token", fetch: fetchImpl });

    const error = await client.createProject({ slug: "x", name: "x" }).catch((value: unknown) => value);
    expect(error).toBeInstanceOf(ControlApiError);
    expect(error).toMatchObject({
      code: "VALIDATION_FAILED",
      message: "Slug inválido",
      status: 400,
      hint: "Usa kebab-case"
    });
  });

  it("maps a bare 401 to a local session message", async () => {
    const { fetchImpl } = fetchSpy(new Response("", { status: 401 }));
    const client = new ControlClient({ token: "expired", fetch: fetchImpl });

    await expect(client.listProjects()).rejects.toMatchObject({
      code: "UNAUTHORIZED",
      status: 401
    });
  });

  it("posts JSON when creating a project", async () => {
    const { fetchImpl, spy } = fetchSpy(jsonResponse(project, 201));
    const client = new ControlClient({ token: "token", fetch: fetchImpl });

    await expect(
      client.createProject({ slug: "paneles-solares", name: "Paneles Solares" })
    ).resolves.toEqual(project);
    const init = spy.mock.calls[0]?.[1];
    expect(init?.method).toBe("POST");
    expect(init?.body).toBe(JSON.stringify({ slug: "paneles-solares", name: "Paneles Solares" }));
    expect((init?.headers as Headers).get("Content-Type")).toBe("application/json");
  });

  it("patches the per-project rate limit with explicit nulls to inherit defaults", async () => {
    const updated = { ...project, rateLimitPermits: 12, rateLimitWindowSeconds: 90, effectiveRateLimitPermits: 12 };
    const spy = vi
      .fn()
      .mockResolvedValueOnce(jsonResponse(updated))
      .mockResolvedValueOnce(jsonResponse(project));
    const fetchImpl = spy as unknown as FetchLike;
    const client = new ControlClient({ token: "token", fetch: fetchImpl });

    await expect(
      client.updateRateLimit(project.id, { permits: 12, windowSeconds: 90 })
    ).resolves.toEqual(updated);
    expect(spy.mock.calls[0]?.[0]).toBe(`/api/v1/projects/${project.id}/rate-limit`);
    expect(spy.mock.calls[0]?.[1]?.method).toBe("PATCH");
    expect(spy.mock.calls[0]?.[1]?.body).toBe(JSON.stringify({ permits: 12, windowSeconds: 90 }));

    await client.updateRateLimit(project.id, { permits: null, windowSeconds: null });
    expect(spy.mock.calls[1]?.[1]?.body).toBe(JSON.stringify({ permits: null, windowSeconds: null }));
  });

  it("returns the one-time full key without storing it on the client", async () => {
    const created = {
      id: "key-1",
      projectId: project.id,
      kind: "Public",
      prefix: "db_public_ab12cd",
      key: "db_public_ab12cd34ef56",
      label: "astro",
      createdAt: project.createdAt
    };
    const { fetchImpl } = fetchSpy(jsonResponse(created, 201));
    const client = new ControlClient({ token: "token", fetch: fetchImpl });

    await expect(
      client.createKey(project.id, { kind: "Public", label: "astro" })
    ).resolves.toEqual(created);
    expect(client.token).toBe("token");
    expect(JSON.stringify(client)).not.toContain(created.key);
  });

  it("accepts 204 for destructive operations", async () => {
    const { fetchImpl, spy } = fetchSpy(new Response(null, { status: 204 }));
    const client = new ControlClient({ token: "token", fetch: fetchImpl });

    await expect(client.revokeKey(project.id, "key-1")).resolves.toBeUndefined();
    expect(spy.mock.calls[0]?.[1]?.method).toBe("DELETE");
  });

  it("forwards an AbortSignal", async () => {
    const { fetchImpl, spy } = fetchSpy(jsonResponse([]));
    const client = new ControlClient({ token: "token", fetch: fetchImpl });
    const controller = new AbortController();

    await client.listBuckets(project.id, controller.signal);
    expect(spy.mock.calls[0]?.[1]?.signal).toBe(controller.signal);
  });

  it("maps network failures without leaking the token", async () => {
    const fetchImpl: FetchLike = vi.fn().mockRejectedValue(new TypeError("Failed to fetch"));
    const client = new ControlClient({ token: "super-secret", fetch: fetchImpl });

    const error = await client.listProjects().catch((value: unknown) => value);
    expect(error).toMatchObject({ code: "NETWORK_ERROR", status: 0 });
    expect((error as Error).message).not.toContain("super-secret");
  });

  it("rejects malformed JSON responses", async () => {
    const { fetchImpl } = fetchSpy(new Response("not-json", { status: 200 }));
    const client = new ControlClient({ token: "token", fetch: fetchImpl });

    await expect(client.listFunctions(project.id)).rejects.toMatchObject({
      code: "INVALID_RESPONSE"
    });
  });

  it("allows replacing the token after a rejected session", async () => {
    const { fetchImpl } = fetchSpy(jsonResponse([]));
    const client = new ControlClient({ fetch: fetchImpl });
    client.setToken("first");
    client.setToken(null);
    await expect(client.listProjects()).rejects.toMatchObject({ code: "NO_SESSION" });

    client.setToken("second");
    await expect(client.listProjects()).resolves.toEqual([]);
  });

  it("reads public schema tables from the fixed Control Plane route", async () => {
    const tables = [{ name: "contactos" }, { name: "paneles" }];
    const { fetchImpl, spy } = fetchSpy(jsonResponse(tables));
    const client = new ControlClient({ token: "token", fetch: fetchImpl });

    await expect(client.listSchemaTables(project.id)).resolves.toEqual(tables);
    expect(spy.mock.calls[0]?.[0]).toBe(
      `/api/v1/projects/${project.id}/schema/tables`
    );
    expect((spy.mock.calls[0]?.[1]?.headers as Headers).get("X-DomiBase-Admin-Token")).toBe(
      "token"
    );
  });

  it("reads public schema views and functions without sending query parameters", async () => {
    const views = [{ name: "resumen_contactos" }];
    const functions = [{ name: "normalizar", arguments: "valor text", returnType: "text" }];
    const viewFetch = fetchSpy(jsonResponse(views));
    const functionFetch = fetchSpy(jsonResponse(functions));

    await expect(
      new ControlClient({ token: "token", fetch: viewFetch.fetchImpl }).listSchemaViews(project.id)
    ).resolves.toEqual(views);
    await expect(
      new ControlClient({ token: "token", fetch: functionFetch.fetchImpl }).listSchemaFunctions(project.id)
    ).resolves.toEqual(functions);

    expect(viewFetch.spy.mock.calls[0]?.[0]).toBe(
      `/api/v1/projects/${project.id}/schema/views`
    );
    expect(functionFetch.spy.mock.calls[0]?.[0]).toBe(
      `/api/v1/projects/${project.id}/schema/functions`
    );
  });

  it("maps schema inspection errors to the canonical envelope", async () => {
    const { fetchImpl } = fetchSpy(
      jsonResponse({ error: { code: "NOT_FOUND", message: "Proyecto no encontrado" } }, 404)
    );
    const client = new ControlClient({ token: "token", fetch: fetchImpl });

    await expect(client.listSchemaTables(project.id)).rejects.toMatchObject({
      code: "NOT_FOUND",
      message: "Proyecto no encontrado",
      status: 404
    });
  });

  it("previews rows with only allowlisted query parameters and an anonymous role reported by the server", async () => {
    const result = {
      role: "anon",
      columns: ["id", "email"],
      rows: [{ id: "abc", email: "ana@example.test" }],
      rowCount: 1,
      total: 1,
      truncated: false
    };
    const { fetchImpl, spy } = fetchSpy(jsonResponse(result));
    const client = new ControlClient({ token: "token", fetch: fetchImpl });
    const controller = new AbortController();

    await expect(
      client.previewTableRows(
        project.id,
        "contactos",
        {
          select: "id,email",
          filters: ["email.eq.ana@example.test", "estado.eq.nuevo"],
          order: "email.asc",
          limit: 25,
          offset: 10
        },
        controller.signal
      )
    ).resolves.toEqual(result);

    const url = new URL(spy.mock.calls[0]?.[0] as string, "http://localhost");
    expect(url.pathname).toBe(`/api/v1/projects/${project.id}/data/tables/contactos/rows`);
    expect(url.searchParams.get("select")).toBe("id,email");
    expect(url.searchParams.getAll("f")).toEqual([
      "email.eq.ana@example.test",
      "estado.eq.nuevo"
    ]);
    expect(url.searchParams.get("order")).toBe("email.asc");
    expect(url.searchParams.get("limit")).toBe("25");
    expect(url.searchParams.get("offset")).toBe("10");
    expect(url.searchParams.has("role")).toBe(false);
    expect(url.searchParams.has("database")).toBe(false);
    expect(url.searchParams.has("apikey")).toBe(false);
    expect(spy.mock.calls[0]?.[1]?.body).toBeUndefined();
    expect(spy.mock.calls[0]?.[1]?.signal).toBe(controller.signal);
    expect((spy.mock.calls[0]?.[1]?.headers as Headers).get("X-DomiBase-Admin-Token")).toBe("token");
  });

  it("omits empty preview options instead of sending them to the server", async () => {
    const { fetchImpl, spy } = fetchSpy(jsonResponse({ role: "anon", columns: [], rows: [], rowCount: 0, total: 0, truncated: false }));
    const client = new ControlClient({ token: "token", fetch: fetchImpl });

    await client.previewTableRows(project.id, "contactos", {
      select: "",
      filters: [""],
      order: "",
      limit: 50
    });

    const url = new URL(spy.mock.calls[0]?.[0] as string, "http://localhost");
    expect(url.searchParams.has("select")).toBe(false);
    expect(url.searchParams.has("f")).toBe(false);
    expect(url.searchParams.has("order")).toBe(false);
    expect(url.searchParams.get("limit")).toBe("50");
  });

  it("maps preview validation errors to the canonical envelope", async () => {
    const { fetchImpl } = fetchSpy(
      jsonResponse(
        {
          error: {
            code: "VALIDATION_ERROR",
            message: "The preview request is not valid.",
            hint: "Filters must use column.operator.value."
          }
        },
        400
      )
    );
    const client = new ControlClient({ token: "token", fetch: fetchImpl });

    await expect(
      client.previewTableRows(project.id, "contactos", { filters: ["email"] })
    ).rejects.toMatchObject({
      code: "VALIDATION_ERROR",
      status: 400,
      hint: "Filters must use column.operator.value."
    });
  });

  it("reads and mutates RLS policies through the fixed project-scoped routes", async () => {
    const policy = {
      name: "contactos_select",
      commands: ["SELECT"],
      roles: ["anon"],
      using: "true",
      withCheck: null
    };
    const mutation = { action: "policy.create", table: "contactos", object: policy.name };
    const listFetch = fetchSpy(jsonResponse([policy]));
    const createFetch = fetchSpy(jsonResponse(mutation));
    const input = {
      name: policy.name,
      commands: ["SELECT"] as const,
      roles: ["anon"] as const,
      using: "true" as const,
      withCheck: "true" as const
    };
    const controller = new AbortController();

    await expect(
      new ControlClient({ token: "token", fetch: listFetch.fetchImpl })
        .listPolicies(project.id, "contactos", controller.signal)
    ).resolves.toEqual([policy]);
    expect(listFetch.spy.mock.calls[0]?.[0]).toBe(
      `/api/v1/projects/${project.id}/schema/tables/contactos/policies`
    );
    expect(listFetch.spy.mock.calls[0]?.[1]?.signal).toBe(controller.signal);

    const client = new ControlClient({ token: "token", fetch: createFetch.fetchImpl });
    await expect(client.createPolicy(project.id, "contactos", input)).resolves.toEqual(mutation);
    expect(createFetch.spy.mock.calls[0]?.[1]?.method).toBe("POST");
    expect(createFetch.spy.mock.calls[0]?.[1]?.body).toBe(JSON.stringify(input));

    const updateFetch = fetchSpy(jsonResponse({ ...mutation, action: "policy.alter" }));
    await new ControlClient({ token: "token", fetch: updateFetch.fetchImpl })
      .updatePolicy(project.id, "contactos", policy.name, input);
    expect(updateFetch.spy.mock.calls[0]?.[0]).toBe(
      `/api/v1/projects/${project.id}/schema/tables/contactos/policies/${policy.name}`
    );
    expect(updateFetch.spy.mock.calls[0]?.[1]?.method).toBe("PATCH");

    const deleteFetch = fetchSpy(new Response(null, { status: 204 }));
    await new ControlClient({ token: "token", fetch: deleteFetch.fetchImpl })
      .deletePolicy(project.id, "contactos", policy.name);
    expect(deleteFetch.spy.mock.calls[0]?.[0]).toBe(
      `/api/v1/projects/${project.id}/schema/tables/contactos/policies/${policy.name}`
    );
    expect(deleteFetch.spy.mock.calls[0]?.[1]?.method).toBe("DELETE");
  });

  it("posts a bounded read-only query to the fixed Control Plane route", async () => {
    const result = {
      columns: ["id", "nombre"],
      rows: [{ id: 1, nombre: "alfa" }],
      rowCount: 1,
      truncated: false,
      durationMs: 12
    };
    const { fetchImpl, spy } = fetchSpy(jsonResponse(result));
    const client = new ControlClient({ token: "token", fetch: fetchImpl });

    const input = { sql: "SELECT id, nombre FROM contactos", maxRows: 50, timeoutMs: 5000 };
    await expect(client.runSqlQuery(project.id, input)).resolves.toEqual(result);
    expect(spy.mock.calls[0]?.[0]).toBe(`/api/v1/projects/${project.id}/sql/query`);
    expect(spy.mock.calls[0]?.[1]?.method).toBe("POST");
    expect(spy.mock.calls[0]?.[1]?.body).toBe(JSON.stringify(input));
    expect((spy.mock.calls[0]?.[1]?.headers as Headers).get("X-DomiBase-Admin-Token")).toBe("token");
  });

  it("leaves row and time limits to the server when they are omitted", async () => {
    const { fetchImpl, spy } = fetchSpy(jsonResponse({ columns: [], rows: [], rowCount: 0, truncated: false, durationMs: 0 }));
    const client = new ControlClient({ token: "token", fetch: fetchImpl });

    await client.runSqlQuery(project.id, { sql: "SELECT 1" });
    expect(spy.mock.calls[0]?.[1]?.body).toBe(JSON.stringify({ sql: "SELECT 1" }));
  });

  it("maps SQL validation errors to the canonical envelope", async () => {
    const { fetchImpl } = fetchSpy(
      jsonResponse(
        {
          error: {
            code: "VALIDATION_ERROR",
            message: "The SQL statement is not allowed.",
            hint: "Only SELECT statements (optionally starting with WITH) are allowed."
          }
        },
        400
      )
    );
    const client = new ControlClient({ token: "token", fetch: fetchImpl });

    await expect(client.runSqlQuery(project.id, { sql: "DELETE FROM contactos" })).rejects.toMatchObject({
      code: "VALIDATION_ERROR",
      message: "The SQL statement is not allowed.",
      hint: "Only SELECT statements (optionally starting with WITH) are allowed.",
      status: 400
    });
  });

  it("forwards an AbortSignal to the SQL query request", async () => {
    const { fetchImpl, spy } = fetchSpy(jsonResponse({ columns: [], rows: [], rowCount: 0, truncated: false, durationMs: 0 }));
    const client = new ControlClient({ token: "token", fetch: fetchImpl });
    const controller = new AbortController();

    await client.runSqlQuery(project.id, { sql: "SELECT pg_sleep(3)" }, controller.signal);
    expect(spy.mock.calls[0]?.[1]?.signal).toBe(controller.signal);
  });

  it("reads the allowlisted extension catalog from the fixed Control Plane route", async () => {
    const extensions = [{
      name: "pgcrypto",
      description: "Cryptographic functions",
      trusted: true,
      availableVersion: "1.4",
      installedVersion: null,
      available: true,
      installed: false,
      canInstall: true,
      canUninstall: false
    }];
    const { fetchImpl, spy } = fetchSpy(jsonResponse(extensions));
    const client = new ControlClient({ token: "token", fetch: fetchImpl });
    const controller = new AbortController();

    await expect(client.listExtensions(project.id, controller.signal)).resolves.toEqual(extensions);
    expect(spy.mock.calls[0]?.[0]).toBe(`/api/v1/projects/${project.id}/extensions`);
    expect(spy.mock.calls[0]?.[1]?.signal).toBe(controller.signal);
  });

  it("posts only the allowlisted extension name when installing", async () => {
    const result = { name: "pgcrypto", action: "extension.install" };
    const { fetchImpl, spy } = fetchSpy(jsonResponse(result));
    const client = new ControlClient({ token: "token", fetch: fetchImpl });

    await expect(client.installExtension(project.id, "pgcrypto")).resolves.toEqual(result);
    expect(spy.mock.calls[0]?.[0]).toBe(`/api/v1/projects/${project.id}/extensions`);
    expect(spy.mock.calls[0]?.[1]?.method).toBe("POST");
    expect(spy.mock.calls[0]?.[1]?.body).toBe(JSON.stringify({ name: "pgcrypto" }));
    expect((spy.mock.calls[0]?.[1]?.headers as Headers).get("X-DomiBase-Admin-Token")).toBe("token");
  });

  it("sends a DELETE with the extension name in the path", async () => {
    const result = { name: "uuid-ossp", action: "extension.uninstall" };
    const { fetchImpl, spy } = fetchSpy(jsonResponse(result));
    const client = new ControlClient({ token: "token", fetch: fetchImpl });

    await expect(client.uninstallExtension(project.id, "uuid-ossp")).resolves.toEqual(result);
    expect(spy.mock.calls[0]?.[0]).toBe(`/api/v1/projects/${project.id}/extensions/uuid-ossp`);
    expect(spy.mock.calls[0]?.[1]?.method).toBe("DELETE");
  });

  it("maps extension validation errors to the canonical envelope", async () => {
    const { fetchImpl } = fetchSpy(
      jsonResponse(
        {
          error: {
            code: "VALIDATION_ERROR",
            message: "The PostgreSQL extension is not allowed.",
            hint: "Use a name from the extension catalog."
          }
        },
        400
      )
    );
    const client = new ControlClient({ token: "token", fetch: fetchImpl });

    await expect(client.installExtension(project.id, "dblink")).rejects.toMatchObject({
      code: "VALIDATION_ERROR",
      message: "The PostgreSQL extension is not allowed.",
      hint: "Use a name from the extension catalog.",
      status: 400
    });
  });

  it("reads the migration history from the fixed Control Plane route", async () => {
    const history = [{
      version: 1,
      name: "initial_schema",
      checksum: "v1.abc123",
      operationCount: 2,
      appliedAt: "2026-11-17T12:00:00Z"
    }];
    const { fetchImpl, spy } = fetchSpy(jsonResponse(history));
    const client = new ControlClient({ token: "token", fetch: fetchImpl });
    const controller = new AbortController();

    await expect(client.listMigrations(project.id, controller.signal)).resolves.toEqual(history);
    expect(spy.mock.calls[0]?.[0]).toBe(`/api/v1/projects/${project.id}/migrations`);
    expect(spy.mock.calls[0]?.[1]?.signal).toBe(controller.signal);
    expect((spy.mock.calls[0]?.[1]?.headers as Headers).get("X-DomiBase-Admin-Token")).toBe("token");
  });

  it("posts the typed migration plan without extra fields", async () => {
    const summary = {
      version: 2,
      name: "add_contact_policy",
      checksum: "v1.def456",
      operationCount: 1,
      alreadyApplied: false
    };
    const plan = {
      version: 2,
      name: "add_contact_policy",
      operations: [{ type: "drop_table", table: "contactos" }]
    };
    const { fetchImpl, spy } = fetchSpy(jsonResponse(summary));
    const client = new ControlClient({ token: "token", fetch: fetchImpl });

    await expect(client.applyMigration(project.id, plan)).resolves.toEqual(summary);
    expect(spy.mock.calls[0]?.[0]).toBe(`/api/v1/projects/${project.id}/migrations`);
    expect(spy.mock.calls[0]?.[1]?.method).toBe("POST");
    expect(spy.mock.calls[0]?.[1]?.body).toBe(JSON.stringify(plan));
    expect((spy.mock.calls[0]?.[1]?.headers as Headers).get("Content-Type")).toBe("application/json");
  });

  it("lists project backups from the fixed Control Plane route", async () => {
    const { fetchImpl, spy } = fetchSpy(jsonResponse([backup]));
    const client = new ControlClient({ token: "token", fetch: fetchImpl });
    const controller = new AbortController();

    await expect(client.listBackups(project.id, controller.signal)).resolves.toEqual([backup]);
    expect(spy.mock.calls[0]?.[0]).toBe(`/api/v1/projects/${project.id}/backups`);
    expect(spy.mock.calls[0]?.[1]?.signal).toBe(controller.signal);
    expect((spy.mock.calls[0]?.[1]?.headers as Headers).get("X-DomiBase-Admin-Token")).toBe("token");
  });

  it("creates a backup with a bodyless POST", async () => {
    const { fetchImpl, spy } = fetchSpy(jsonResponse(backup, 201));
    const client = new ControlClient({ token: "token", fetch: fetchImpl });

    await expect(client.createBackup(project.id)).resolves.toEqual(backup);
    expect(spy.mock.calls[0]?.[0]).toBe(`/api/v1/projects/${project.id}/backups`);
    expect(spy.mock.calls[0]?.[1]?.method).toBe("POST");
    expect(spy.mock.calls[0]?.[1]?.body).toBeUndefined();
  });

  it("downloads the opaque dump with the token in a header and no user-controlled path", async () => {
    const bytes = new Uint8Array([0x50, 0x47, 0x44, 0x4d, 0x50]);
    const { fetchImpl, spy } = fetchSpy(new Response(bytes, { status: 200 }));
    const client = new ControlClient({ token: "token", fetch: fetchImpl });
    const controller = new AbortController();

    const blob = await client.downloadBackup(project.id, backup.id, controller.signal);
    expect(blob.size).toBe(bytes.length);
    expect(spy.mock.calls[0]?.[0]).toBe(
      `/api/v1/projects/${project.id}/backups/${backup.id}/download`
    );
    const init = spy.mock.calls[0]?.[1];
    expect((init?.headers as Headers).get("X-DomiBase-Admin-Token")).toBe("token");
    expect(init?.signal).toBe(controller.signal);
  });

  it("refuses a backup download without a session", async () => {
    const { fetchImpl, spy } = fetchSpy(new Response(new Uint8Array()));
    const client = new ControlClient({ fetch: fetchImpl });

    await expect(client.downloadBackup(project.id, backup.id)).rejects.toMatchObject({
      code: "NO_SESSION",
      status: 401
    });
    expect(spy).not.toHaveBeenCalled();
  });

  it("deletes a backup with a bodyless DELETE", async () => {
    const { fetchImpl, spy } = fetchSpy(new Response(null, { status: 204 }));
    const client = new ControlClient({ token: "token", fetch: fetchImpl });

    await expect(client.deleteBackup(project.id, backup.id)).resolves.toBeUndefined();
    expect(spy.mock.calls[0]?.[0]).toBe(`/api/v1/projects/${project.id}/backups/${backup.id}`);
    expect(spy.mock.calls[0]?.[1]?.method).toBe("DELETE");
  });

  it("sends the exact slug in the restore confirmation header", async () => {
    const result = { backupId: backup.id, projectId: project.id, status: "Ready" };
    const { fetchImpl, spy } = fetchSpy(jsonResponse(result));
    const client = new ControlClient({ token: "token", fetch: fetchImpl });
    const controller = new AbortController();

    await expect(
      client.restoreBackup(project.id, backup.id, project.slug, controller.signal)
    ).resolves.toEqual(result);
    expect(spy.mock.calls[0]?.[0]).toBe(
      `/api/v1/projects/${project.id}/backups/${backup.id}/restore`
    );
    expect(spy.mock.calls[0]?.[1]?.method).toBe("POST");
    const headers = spy.mock.calls[0]?.[1]?.headers as Headers;
    expect(headers.get("X-DomiBase-Admin-Token")).toBe("token");
    expect(headers.get("X-DomiBase-Confirm")).toBe("paneles-solares");
    expect(spy.mock.calls[0]?.[1]?.signal).toBe(controller.signal);
  });

  it("maps backup validation errors to the canonical envelope", async () => {
    const { fetchImpl } = fetchSpy(
      jsonResponse(
        {
          error: {
            code: "VALIDATION_ERROR",
            message: "Confirmation does not match the project slug.",
            hint: "Send the exact project slug."
          }
        },
        400
      )
    );
    const client = new ControlClient({ token: "token", fetch: fetchImpl });

    await expect(client.restoreBackup(project.id, backup.id, "otro-slug")).rejects.toMatchObject({
      code: "VALIDATION_ERROR",
      message: "Confirmation does not match the project slug.",
      hint: "Send the exact project slug.",
      status: 400
    });
  });

  it("maps migration conflicts and validation errors to the canonical envelope", async () => {
    const conflict = fetchSpy(
      jsonResponse(
        { error: { code: "CONFLICT", message: "Migration version already applied." } },
        409
      )
    );
    await expect(
      new ControlClient({ token: "token", fetch: conflict.fetchImpl }).applyMigration(project.id, {
        version: 1,
        name: "initial_schema",
        operations: []
      })
    ).rejects.toMatchObject({ code: "CONFLICT", status: 409 });

    const invalid = fetchSpy(
      jsonResponse(
        {
          error: {
            code: "VALIDATION_ERROR",
            message: "The migration is not valid.",
            hint: "Migration name must be a lowercase SQL-safe identifier."
          }
        },
        400
      )
    );
    await expect(
      new ControlClient({ token: "token", fetch: invalid.fetchImpl }).applyMigration(project.id, {
        version: 1,
        name: "Initial Schema",
        operations: []
      })
    ).rejects.toMatchObject({
      code: "VALIDATION_ERROR",
      status: 400,
      hint: "Migration name must be a lowercase SQL-safe identifier."
    });
  });

  it("reads audit rows with allowlisted, URL-encoded filters and the admin token", async () => {
    const page = {
      items: [{
        id: "33333333-3333-7333-8333-333333333333",
        occurredAt: "2026-11-18T11:00:00Z",
        actor: "admin",
        action: "api_key.create",
        targetType: "api_key",
        targetId: "44444444-4444-7444-8444-444444444444",
        projectId: project.id,
        details: "{\"Prefix\":\"db_public_\"}",
        correlationId: null
      }],
      total: 1,
      limit: 20,
      offset: 0
    };
    const { fetchImpl, spy } = fetchSpy(jsonResponse(page));
    const client = new ControlClient({ token: "token", fetch: fetchImpl });
    const controller = new AbortController();

    await expect(
      client.listAudit(
        {
          projectId: project.id,
          action: "api_key.create",
          from: "2026-11-18T00:00:00.000Z",
          limit: 20,
          offset: 0,
          actor: "",
          unknown: "ignored"
        } as AuditQuery,
        controller.signal
      )
    ).resolves.toEqual(page);

    const url = new URL(spy.mock.calls[0]?.[0] as string, "http://localhost");
    expect(url.pathname).toBe("/api/v1/audit");
    expect(url.searchParams.get("projectId")).toBe(project.id);
    expect(url.searchParams.get("action")).toBe("api_key.create");
    expect(url.searchParams.get("from")).toBe("2026-11-18T00:00:00.000Z");
    expect(url.searchParams.get("limit")).toBe("20");
    expect(url.searchParams.has("actor")).toBe(false);
    expect(url.searchParams.has("unknown")).toBe(false);
    expect(spy.mock.calls[0]?.[1]?.signal).toBe(controller.signal);
    expect((spy.mock.calls[0]?.[1]?.headers as Headers).get("X-DomiBase-Admin-Token")).toBe("token");
  });

  it("reads provisioning steps from the project-scoped Control Plane route", async () => {
    const operations = [{
      id: "55555555-5555-7555-8555-555555555555",
      projectId: project.id,
      step: "create_database",
      status: "Succeeded",
      attempt: 1,
      error: null,
      correlationId: null,
      startedAt: "2026-11-18T10:00:00Z",
      completedAt: "2026-11-18T10:00:02Z"
    }];
    const { fetchImpl, spy } = fetchSpy(jsonResponse(operations));
    const client = new ControlClient({ token: "token", fetch: fetchImpl });
    const controller = new AbortController();

    await expect(
      client.listProvisioningOperations(project.id, controller.signal)
    ).resolves.toEqual(operations);
    expect(spy.mock.calls[0]?.[0]).toBe(
      `/api/v1/projects/${project.id}/provisioning-operations`
    );
    expect(spy.mock.calls[0]?.[1]?.signal).toBe(controller.signal);
    expect((spy.mock.calls[0]?.[1]?.headers as Headers).get("X-DomiBase-Admin-Token")).toBe("token");
  });

  it("maps audit validation and provisioning errors to the canonical envelope", async () => {
    const invalid = fetchSpy(
      jsonResponse({ error: { code: "VALIDATION_ERROR", message: "Parámetro desconocido." } }, 400)
    );
    await expect(
      new ControlClient({ token: "token", fetch: invalid.fetchImpl }).listAudit({ action: "x" })
    ).rejects.toMatchObject({ code: "VALIDATION_ERROR", status: 400 });

    const missing = fetchSpy(
      jsonResponse({ error: { code: "NOT_FOUND", message: "Proyecto no encontrado." } }, 404)
    );
    await expect(
      new ControlClient({ token: "token", fetch: missing.fetchImpl }).listProvisioningOperations(project.id)
    ).rejects.toMatchObject({ code: "NOT_FOUND", status: 404 });
  });

  it("exchanges owner credentials for a session token without needing an existing token", async () => {
    const session = { token: "dbsess_payload.signature", expiresAt: "2026-11-19T00:00:00Z" };
    const { fetchImpl, spy } = fetchSpy(jsonResponse(session));
    const client = new ControlClient({ fetch: fetchImpl });

    await expect(client.login("owner", "owner-password")).resolves.toEqual(session);
    expect(spy.mock.calls[0]?.[0]).toBe("/admin/v1/login");
    const init = spy.mock.calls[0]?.[1];
    expect(init?.method).toBe("POST");
    expect(init?.body).toBe(JSON.stringify({ username: "owner", password: "owner-password" }));
    expect((init?.headers as Headers).get("Content-Type")).toBe("application/json");
    expect((init?.headers as Headers).get("X-DomiBase-Admin-Token")).toBeNull();
    expect(client.token).toBeNull();
  });

  it("maps invalid login credentials to the canonical error envelope", async () => {
    const { fetchImpl } = fetchSpy(
      jsonResponse({ error: { code: "INVALID_CREDENTIALS", message: "Usuario o contraseña incorrectos." } }, 401)
    );
    const client = new ControlClient({ fetch: fetchImpl });

    await expect(client.login("owner", "wrong")).rejects.toMatchObject({
      code: "INVALID_CREDENTIALS",
      message: "Usuario o contraseña incorrectos.",
      status: 401
    });
  });

  it("allows overriding the login route for tests", async () => {
    const session = { token: "dbsess_x.y", expiresAt: "2026-11-19T00:00:00Z" };
    const { fetchImpl, spy } = fetchSpy(jsonResponse(session));
    const client = new ControlClient({ baseUrl: "/custom/api/v1", loginUrl: "/custom/login", fetch: fetchImpl });

    await client.login("owner", "owner-password");
    expect(spy.mock.calls[0]?.[0]).toBe("/custom/login");
  });

  it("deletes a project with an explicit slug confirmation", async () => {
    const { fetchImpl, spy } = fetchSpy(new Response(null, { status: 204 }));
    const client = new ControlClient({ token: "token", fetch: fetchImpl });

    await expect(client.deleteProject(project.id, project.slug)).resolves.toBeUndefined();
    expect(spy.mock.calls[0]?.[0]).toBe(`/api/v1/projects/${project.id}`);
    const init = spy.mock.calls[0]?.[1];
    expect(init?.method).toBe("DELETE");
    expect((init?.headers as Headers).get("X-DomiBase-Confirm-Delete")).toBe("delete");
    expect(init?.body).toBe(JSON.stringify({ confirmSlug: project.slug }));
  });

  it("reads validated column metadata from the fixed Control Plane route", async () => {
    const columns = [{
      name: "id",
      type: "int8",
      dataType: "bigint",
      nullable: false,
      default: null,
      primaryKey: true,
      unique: false,
      identity: true,
      foreignTable: null,
      foreignColumn: null
    }];
    const { fetchImpl, spy } = fetchSpy(jsonResponse(columns));
    const client = new ControlClient({ token: "token", fetch: fetchImpl });

    await expect(client.listSchemaColumns(project.id, "contactos")).resolves.toEqual(columns);
    expect(spy.mock.calls[0]?.[0]).toBe(`/api/v1/projects/${project.id}/schema/tables/contactos/columns`);
  });

  it("sends schema mutations without SQL, roles or database names", async () => {
    const mutation = { action: "schema.table.create", table: "contactos", object: null };
    const { fetchImpl, spy } = fetchSpy(jsonResponse(mutation));
    const client = new ControlClient({ token: "token", fetch: fetchImpl });

    await expect(client.createTable(project.id, {
      name: "contactos",
      columns: [{ name: "id", type: "int8", primaryKey: true, identity: true }]
    })).resolves.toEqual(mutation);
    expect(spy.mock.calls[0]?.[0]).toBe(`/api/v1/projects/${project.id}/schema/tables`);
    expect(spy.mock.calls[0]?.[1]?.body).not.toContain("DROP");
  });

  it("bounds row edits to validated filters and never forwards role or database", async () => {
    const edit = { affected: 1, rows: [{ id: 1 }] };
    const { fetchImpl, spy } = fetchSpy(jsonResponse(edit));
    const client = new ControlClient({ token: "token", fetch: fetchImpl });

    await expect(client.updateRows(project.id, "contactos", { email: "a@b.test" }, ["id.eq.1"])).resolves.toEqual(edit);
    const url = new URL(spy.mock.calls[0]?.[0] as string, "http://localhost");
    expect(url.pathname).toBe(`/api/v1/projects/${project.id}/data/tables/contactos/rows`);
    expect(url.searchParams.getAll("f")).toEqual(["id.eq.1"]);
    expect(url.searchParams.has("role")).toBe(false);
    expect(url.searchParams.has("database")).toBe(false);
    expect(url.searchParams.has("apikey")).toBe(false);
  });

  it("exposes the public API URL without credentials", () => {
    const client = new ControlClient({ baseUrl: "http://127.0.0.1:5080/api/v1" });

    expect(client.apiUrl).toBe("http://127.0.0.1:5080");
    expect(JSON.stringify(client)).not.toContain("secret");
  });
});

describe("ControlClient authentication administration", () => {
  const authUser = {
    id: "66666666-6666-7666-8666-666666666666",
    email: "ana@example.test",
    displayName: "Ana",
    phone: null,
    providers: ["email"],
    roleIds: ["77777777-7777-7777-8777-777777777777"],
    roleNames: ["admin"],
    emailVerifiedAt: "2026-12-01T10:00:00Z",
    lastSignInAt: null,
    bannedUntil: null,
    disabledAt: null,
    createdAt: "2026-12-01T09:00:00Z"
  };
  const userPage = { items: [authUser], page: 1, pageSize: 25, total: 1 };
  const role = {
    id: "77777777-7777-7777-8777-777777777777",
    name: "admin",
    description: "Administradores",
    createdAt: "2026-12-01T09:00:00Z",
    userCount: 1,
    permissionCount: 2
  };
  const permission = {
    id: "88888888-8888-7888-8888-888888888888",
    name: "contactos.read",
    resource: "contactos",
    action: "read",
    description: null,
    createdAt: "2026-12-01T09:00:00Z"
  };
  const session = {
    id: "99999999-9999-7999-8999-999999999999",
    userId: authUser.id,
    userEmail: authUser.email,
    createdAt: "2026-12-01T10:00:00Z",
    lastUsedAt: null,
    expiresAt: "2026-12-08T10:00:00Z",
    consumedAt: null,
    revokedAt: null,
    userAgent: "vitest",
    ip: "127.0.0.1"
  };
  const settings = {
    allowSignups: true,
    requireEmailConfirmation: false,
    passwordMinLength: 8,
    accessTokenLifetimeMinutes: 15,
    refreshTokenLifetimeDays: 7,
    siteUrl: "https://app.example.test",
    redirectUrls: ["https://app.example.test/auth/callback"],
    updatedAt: "2026-12-01T09:00:00Z"
  };

  function clientFor(response: Response): { client: ControlClient; spy: ReturnType<typeof vi.fn> } {
    const { fetchImpl, spy } = fetchSpy(response);
    return { client: new ControlClient({ token: "token", fetch: fetchImpl }), spy };
  }

  it("lists users with allowlisted query parameters only", async () => {
    const { client, spy } = clientFor(jsonResponse(userPage));
    const controller = new AbortController();

    await expect(
      client.listAuthUsers(
        project.id,
        { search: " ana@example.test ", status: "active", page: 2, pageSize: 10 },
        controller.signal
      )
    ).resolves.toEqual(userPage);

    const url = new URL(spy.mock.calls[0]?.[0] as string, "http://localhost");
    expect(url.pathname).toBe(`/api/v1/projects/${project.id}/auth/users`);
    expect(url.searchParams.get("search")).toBe("ana@example.test");
    expect(url.searchParams.get("status")).toBe("active");
    expect(url.searchParams.get("page")).toBe("2");
    expect(url.searchParams.get("pageSize")).toBe("10");
    expect(spy.mock.calls[0]?.[1]?.signal).toBe(controller.signal);
  });

  it("creates a user with a JSON body and without a status field", async () => {
    const { client, spy } = clientFor(jsonResponse(authUser, 201));

    await expect(
      client.createAuthUser(project.id, {
        email: "ana@example.test",
        password: "Sup3r-Secret",
        displayName: "Ana",
        emailConfirmed: true,
        roleIds: [role.id]
      })
    ).resolves.toEqual(authUser);

    expect(spy.mock.calls[0]?.[0]).toBe(`/api/v1/projects/${project.id}/auth/users`);
    expect(spy.mock.calls[0]?.[1]?.method).toBe("POST");
    expect(spy.mock.calls[0]?.[1]?.body).toBe(
      JSON.stringify({
        email: "ana@example.test",
        password: "Sup3r-Secret",
        displayName: "Ana",
        emailConfirmed: true,
        roleIds: [role.id]
      })
    );
  });

  it("patches a user, sets password and replaces roles on scoped subroutes", async () => {
    const patch = clientFor(jsonResponse(authUser));
    await patch.client.updateAuthUser(project.id, authUser.id, {
      displayName: "Ana M.",
      emailConfirmed: false,
      disabled: true
    });
    expect(patch.spy.mock.calls[0]?.[0]).toBe(
      `/api/v1/projects/${project.id}/auth/users/${authUser.id}`
    );
    expect(patch.spy.mock.calls[0]?.[1]?.method).toBe("PATCH");
    expect(patch.spy.mock.calls[0]?.[1]?.body).toBe(
      JSON.stringify({ displayName: "Ana M.", emailConfirmed: false, disabled: true })
    );

    const password = clientFor(new Response(null, { status: 204 }));
    await expect(
      password.client.setAuthUserPassword(project.id, authUser.id, "N3w-Secret")
    ).resolves.toBeUndefined();
    expect(password.spy.mock.calls[0]?.[0]).toBe(
      `/api/v1/projects/${project.id}/auth/users/${authUser.id}/password`
    );
    expect(password.spy.mock.calls[0]?.[1]?.method).toBe("PUT");
    expect(password.spy.mock.calls[0]?.[1]?.body).toBe(JSON.stringify({ password: "N3w-Secret" }));

    const roles = clientFor(new Response(null, { status: 204 }));
    await roles.client.setAuthUserRoles(project.id, authUser.id, [role.id]);
    expect(roles.spy.mock.calls[0]?.[0]).toBe(
      `/api/v1/projects/${project.id}/auth/users/${authUser.id}/roles`
    );
    expect(roles.spy.mock.calls[0]?.[1]?.method).toBe("PUT");
    expect(roles.spy.mock.calls[0]?.[1]?.body).toBe(JSON.stringify({ roleIds: [role.id] }));
  });

  it("unwraps the revoked session count when the user sessions are cleared", async () => {
    const { client, spy } = clientFor(jsonResponse({ revoked: 3 }));

    await expect(client.revokeAuthUserSessions(project.id, authUser.id)).resolves.toBe(3);
    expect(spy.mock.calls[0]?.[0]).toBe(
      `/api/v1/projects/${project.id}/auth/users/${authUser.id}/sessions`
    );
    expect(spy.mock.calls[0]?.[1]?.method).toBe("DELETE");
  });

  it("lists and revokes sessions on the project-scoped routes", async () => {
    const page = { items: [session], page: 1, pageSize: 25, total: 1 };
    const list = clientFor(jsonResponse(page));
    await expect(
      list.client.listAuthSessions(project.id, { userId: authUser.id, page: 3 })
    ).resolves.toEqual(page);
    const url = new URL(list.spy.mock.calls[0]?.[0] as string, "http://localhost");
    expect(url.pathname).toBe(`/api/v1/projects/${project.id}/auth/sessions`);
    expect(url.searchParams.get("userId")).toBe(authUser.id);
    expect(url.searchParams.get("page")).toBe("3");

    const revoke = clientFor(new Response(null, { status: 204 }));
    await expect(revoke.client.revokeAuthSession(project.id, session.id)).resolves.toBeUndefined();
    expect(revoke.spy.mock.calls[0]?.[0]).toBe(
      `/api/v1/projects/${project.id}/auth/sessions/${session.id}`
    );
    expect(revoke.spy.mock.calls[0]?.[1]?.method).toBe("DELETE");
  });

  it("manages roles and unwraps permission id lists", async () => {
    const list = clientFor(jsonResponse([role]));
    await expect(list.client.listAuthRoles(project.id)).resolves.toEqual([role]);

    const create = clientFor(jsonResponse(role, 201));
    await create.client.createAuthRole(project.id, { name: "admin", description: "Administradores" });
    expect(create.spy.mock.calls[0]?.[1]?.method).toBe("POST");
    expect(create.spy.mock.calls[0]?.[1]?.body).toBe(
      JSON.stringify({ name: "admin", description: "Administradores" })
    );

    const update = clientFor(jsonResponse(role));
    await update.client.updateAuthRole(project.id, role.id, { name: "admin" });
    expect(update.spy.mock.calls[0]?.[0]).toBe(
      `/api/v1/projects/${project.id}/auth/roles/${role.id}`
    );
    expect(update.spy.mock.calls[0]?.[1]?.method).toBe("PATCH");

    const remove = clientFor(new Response(null, { status: 204 }));
    await expect(remove.client.deleteAuthRole(project.id, role.id)).resolves.toBeUndefined();

    const rolePermissions = clientFor(jsonResponse({ permissionIds: [permission.id] }));
    await expect(
      rolePermissions.client.listAuthRolePermissions(project.id, role.id)
    ).resolves.toEqual([permission.id]);

    const setPermissions = clientFor(new Response(null, { status: 204 }));
    await setPermissions.client.setAuthRolePermissions(project.id, role.id, [permission.id]);
    expect(setPermissions.spy.mock.calls[0]?.[0]).toBe(
      `/api/v1/projects/${project.id}/auth/roles/${role.id}/permissions`
    );
    expect(setPermissions.spy.mock.calls[0]?.[1]?.method).toBe("PUT");
    expect(setPermissions.spy.mock.calls[0]?.[1]?.body).toBe(
      JSON.stringify({ permissionIds: [permission.id] })
    );
  });

  it("manages permissions on the project-scoped routes", async () => {
    const list = clientFor(jsonResponse([permission]));
    await expect(list.client.listAuthPermissions(project.id)).resolves.toEqual([permission]);

    const create = clientFor(jsonResponse(permission, 201));
    await create.client.createAuthPermission(project.id, {
      name: "contactos.read",
      resource: "contactos",
      action: "read"
    });
    expect(create.spy.mock.calls[0]?.[1]?.body).toBe(
      JSON.stringify({ name: "contactos.read", resource: "contactos", action: "read" })
    );

    const remove = clientFor(new Response(null, { status: 204 }));
    await expect(
      remove.client.deleteAuthPermission(project.id, permission.id)
    ).resolves.toBeUndefined();
    expect(remove.spy.mock.calls[0]?.[0]).toBe(
      `/api/v1/projects/${project.id}/auth/permissions/${permission.id}`
    );
    expect(remove.spy.mock.calls[0]?.[1]?.method).toBe("DELETE");
  });

  it("reads and patches auth settings", async () => {
    const read = clientFor(jsonResponse(settings));
    await expect(read.client.getAuthSettings(project.id)).resolves.toEqual(settings);
    expect(read.spy.mock.calls[0]?.[0]).toBe(`/api/v1/projects/${project.id}/auth/settings`);

    const patch = clientFor(jsonResponse(settings));
    await patch.client.updateAuthSettings(project.id, {
      allowSignups: false,
      siteUrl: "https://app.example.test"
    });
    expect(patch.spy.mock.calls[0]?.[1]?.method).toBe("PATCH");
    expect(patch.spy.mock.calls[0]?.[1]?.body).toBe(
      JSON.stringify({ allowSignups: false, siteUrl: "https://app.example.test" })
    );
  });

  it("lists audit events with allowlisted filters", async () => {
    const auditPage = {
      items: [
        {
          id: "aaaaaaaa-aaaa-7aaa-8aaa-aaaaaaaaaaaa",
          userId: authUser.id,
          userEmail: authUser.email,
          action: "admin.user_created",
          details: null,
          createdAt: "2026-12-01T09:00:00Z"
        }
      ],
      page: 1,
      pageSize: 25,
      total: 1
    };
    const { client, spy } = clientFor(jsonResponse(auditPage));

    await expect(
      client.listAuthAudit(project.id, { action: " admin.user_created ", page: 2, pageSize: 10 })
    ).resolves.toEqual(auditPage);

    const url = new URL(spy.mock.calls[0]?.[0] as string, "http://localhost");
    expect(url.pathname).toBe(`/api/v1/projects/${project.id}/auth/audit`);
    expect(url.searchParams.get("action")).toBe("admin.user_created");
    expect(url.searchParams.get("page")).toBe("2");
    expect(url.searchParams.get("pageSize")).toBe("10");
  });

  it("maps auth admin errors to the canonical envelope", async () => {
    const { fetchImpl } = fetchSpy(
      jsonResponse(
        { error: { code: "CONFLICT", message: "Ya existe un usuario con ese email." } },
        409
      )
    );
    const client = new ControlClient({ token: "token", fetch: fetchImpl });

    await expect(
      client.createAuthUser(project.id, { email: "ana@example.test", password: "Sup3r-Secret" })
    ).rejects.toMatchObject({ code: "CONFLICT", status: 409 });
  });

  it("manages storage buckets and objects on the control routes", async () => {
    const bucket = {
      id: "33333333-3333-7333-8333-333333333333",
      name: "documentos",
      publicAccess: false,
      createdAt: "2026-12-01T09:00:00Z"
    };
    const storageObject = {
      id: "44444444-4444-7444-8444-444444444444",
      path: "notas/hola.txt",
      contentType: "text/plain",
      size: 5,
      etag: "abc123",
      createdAt: "2026-12-01T09:01:00Z"
    };

    const create = clientFor(jsonResponse(bucket, 201));
    await expect(
      create.client.createBucket(project.id, { name: "documentos", publicAccess: false })
    ).resolves.toEqual(bucket);
    expect(create.spy.mock.calls[0]?.[0]).toBe(`/api/v1/projects/${project.id}/buckets`);
    expect(create.spy.mock.calls[0]?.[1]?.method).toBe("POST");
    expect(create.spy.mock.calls[0]?.[1]?.body).toBe(
      JSON.stringify({ name: "documentos", publicAccess: false })
    );

    const list = clientFor(jsonResponse([storageObject]));
    await expect(
      list.client.listObjects(project.id, bucket.id, "notas/")
    ).resolves.toEqual([storageObject]);
    const listUrl = new URL(list.spy.mock.calls[0]?.[0] as string, "http://localhost");
    expect(listUrl.pathname).toBe(
      `/api/v1/projects/${project.id}/buckets/${bucket.id}/objects`
    );
    expect(listUrl.searchParams.get("prefix")).toBe("notas/");

    const upload = clientFor(jsonResponse(storageObject));
    const file = new File(["hola"], "hola.txt", { type: "text/plain" });
    await expect(
      upload.client.uploadObject(project.id, bucket.id, "notas/hola.txt", file)
    ).resolves.toEqual(storageObject);
    expect(upload.spy.mock.calls[0]?.[0]).toBe(
      `/api/v1/projects/${project.id}/buckets/${bucket.id}/objects/notas/hola.txt`
    );
    expect(upload.spy.mock.calls[0]?.[1]?.method).toBe("POST");
    expect(upload.spy.mock.calls[0]?.[1]?.body).toBe(file);
    expect(
      (upload.spy.mock.calls[0]?.[1]?.headers as Headers).get("Content-Type")
    ).toBe("text/plain");

    const signed = clientFor(jsonResponse({ url: "/storage/v1/documentos/notas/hola.txt?expires=1&signature=abc" }));
    await expect(
      signed.client.createSignedObjectUrl(project.id, bucket.id, "notas/hola.txt", 600)
    ).resolves.toMatchObject({ url: expect.stringContaining("/storage/v1/") });
    expect(signed.spy.mock.calls[0]?.[0]).toBe(
      `/api/v1/projects/${project.id}/buckets/${bucket.id}/signed/notas/hola.txt?expiresIn=600`
    );
    expect(signed.spy.mock.calls[0]?.[1]?.method).toBe("POST");

    const removeObject = clientFor(new Response(null, { status: 204 }));
    await expect(
      removeObject.client.deleteObject(project.id, bucket.id, "notas/hola.txt")
    ).resolves.toBeUndefined();
    expect(removeObject.spy.mock.calls[0]?.[1]?.method).toBe("DELETE");

    const removeBucket = clientFor(new Response(null, { status: 204 }));
    await expect(
      removeBucket.client.deleteBucket(project.id, bucket.id)
    ).resolves.toBeUndefined();
    expect(removeBucket.spy.mock.calls[0]?.[0]).toBe(
      `/api/v1/projects/${project.id}/buckets/${bucket.id}`
    );
    expect(removeBucket.spy.mock.calls[0]?.[1]?.method).toBe("DELETE");
  });

  it("builds absolute storage URLs against the public API origin", () => {
    const { client } = clientFor(jsonResponse([]));
    expect(client.absoluteStorageUrl("/storage/v1/bucket/foto.jpg?expires=1&signature=abc"))
      .toBe("http://localhost:5080/storage/v1/bucket/foto.jpg?expires=1&signature=abc");
    expect(client.absoluteStorageUrl("storage/v1/bucket/foto.jpg"))
      .toBe("http://localhost:5080/storage/v1/bucket/foto.jpg");
    expect(client.absoluteStorageUrl("https://cdn.example.test/foto.jpg"))
      .toBe("https://cdn.example.test/foto.jpg");
  });

  it("downloads storage objects as blobs without putting the token in the URL", async () => {
    const { client, spy } = clientFor(new Response("contenido", { status: 200 }));
    const blob = await client.downloadObject(
      project.id,
      "33333333-3333-7333-8333-333333333333",
      "notas/hola.txt"
    );
    expect(await blob.text()).toBe("contenido");
    const url = spy.mock.calls[0]?.[0] as string;
    expect(url).toBe(
      `/api/v1/projects/${project.id}/buckets/33333333-3333-7333-8333-333333333333/objects/notas/hola.txt`
    );
    expect(url).not.toContain("token");
    expect(
      (spy.mock.calls[0]?.[1]?.headers as Headers).get("X-DomiBase-Admin-Token")
    ).toBe("token");
  });
});
