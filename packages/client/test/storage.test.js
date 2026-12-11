import assert from "node:assert/strict";
import { describe, it } from "node:test";
import {
  createTestClient,
  errorResponse,
  firstCall,
  jsonResponse,
  PUBLIC_KEY
} from "./helpers.js";

const STORED_OBJECT = {
  id: "44444444-4444-7444-8444-444444444444",
  path: "notas/hola.txt",
  contentType: "text/plain",
  size: 5,
  etag: "abc123",
  createdAt: "2026-12-01T09:01:00Z"
};

describe("storage", () => {
  it("exposes db.storage.from(bucket) on the client", () => {
    const { client } = createTestClient();
    assert.equal(typeof client.storage.from, "function");
    const bucket = client.storage.from("documentos");
    for (const method of ["upload", "download", "list", "remove", "move", "createSignedUrl"]) {
      assert.equal(typeof bucket[method], "function", method);
    }
  });

  it("uploads raw bytes to /storage/v1/{bucket}/{path} with the public key", async () => {
    const { client, calls } = createTestClient({
      handler: () => jsonResponse({ data: STORED_OBJECT })
    });

    const result = await client.storage.from("documentos").upload("notas/hola.txt", "hola");

    assert.equal(result.error, null);
    assert.deepEqual(result.data, STORED_OBJECT);
    const call = firstCall(calls);
    assert.equal(call.url, "http://localhost:5080/storage/v1/documentos/notas/hola.txt");
    assert.equal(call.method, "POST");
    assert.equal(call.headers.apikey, PUBLIC_KEY);
    assert.equal(call.headers["Content-Type"], "text/plain");
    assert.equal(call.body, "hola");
  });

  it("uploads a Blob keeping its content type", async () => {
    const { client, calls } = createTestClient({
      handler: () => jsonResponse({ data: STORED_OBJECT })
    });
    const blob = new Blob(["hola"], { type: "text/plain" });

    await client.storage.from("documentos").upload("notas/hola.txt", blob);

    const call = firstCall(calls);
    assert.equal(call.headers["Content-Type"], "text/plain");
    assert.equal(call.body, blob);
  });

  it("lists objects with an optional prefix", async () => {
    const { client, calls } = createTestClient({
      handler: () => jsonResponse({ data: [STORED_OBJECT] })
    });

    const result = await client.storage.from("documentos").list({ prefix: "notas/" });

    assert.deepEqual(result.data, [STORED_OBJECT]);
    const call = firstCall(calls);
    assert.equal(call.method, "GET");
    assert.ok(call.url.endsWith("/storage/v1/documentos?prefix=notas%2F"), call.url);
  });

  it("downloads the object body as a Blob", async () => {
    const { client, calls } = createTestClient({
      handler: () => new Response("hola", { status: 200 })
    });

    const result = await client.storage.from("documentos").download("notas/hola.txt");

    assert.equal(result.error, null);
    assert.equal(await result.data.text(), "hola");
    assert.equal(firstCall(calls).method, "GET");
  });

  it("normalizes download errors from the server envelope", async () => {
    const { client } = createTestClient({
      handler: () => errorResponse(404, "OBJECT_NOT_FOUND", "Object not found.")
    });

    const result = await client.storage.from("documentos").download("notas/hola.txt");

    assert.equal(result.data, null);
    assert.equal(result.error.code, "OBJECT_NOT_FOUND");
    assert.equal(result.error.status, 404);
  });

  it("removes each path with its own DELETE request", async () => {
    const { client, calls } = createTestClient({
      handler: () => new Response(null, { status: 204 })
    });

    const result = await client.storage.from("documentos").remove(["a.txt", "carpeta/b.txt"]);

    assert.equal(result.data, true);
    assert.equal(calls.length, 2);
    assert.equal(calls[0].method, "DELETE");
    assert.ok(calls[0].url.endsWith("/storage/v1/documentos/a.txt"), calls[0].url);
    assert.ok(calls[1].url.endsWith("/storage/v1/documentos/carpeta/b.txt"), calls[1].url);
  });

  it("surfaces the first removal error instead of swallowing it", async () => {
    const { client } = createTestClient({
      handler: () => errorResponse(403, "FORBIDDEN", "Not authorized.")
    });

    const result = await client.storage.from("documentos").remove(["a.txt"]);

    assert.equal(result.data, null);
    assert.equal(result.error.code, "FORBIDDEN");
  });

  it("moves an object within the bucket via POST /move", async () => {
    const moved = { ...STORED_OBJECT, path: "archivada/hola.txt" };
    const { client, calls } = createTestClient({
      handler: () => jsonResponse({ data: moved })
    });

    const result = await client.storage.from("documentos").move("notas/hola.txt", "archivada/hola.txt");

    assert.equal(result.error, null);
    assert.deepEqual(result.data, moved);
    const call = firstCall(calls);
    assert.equal(call.url, "http://localhost:5080/storage/v1/documentos/move");
    assert.equal(call.method, "POST");
    assert.equal(call.headers.apikey, PUBLIC_KEY);
    assert.deepEqual(JSON.parse(call.body), {
      from: "notas/hola.txt",
      to: "archivada/hola.txt",
      overwrite: false
    });
  });

  it("passes overwrite through on move", async () => {
    const { client, calls } = createTestClient({
      handler: () => jsonResponse({ data: STORED_OBJECT })
    });

    await client.storage.from("documentos").move("a.txt", "b.txt", { overwrite: true });

    assert.deepEqual(JSON.parse(firstCall(calls).body), { from: "a.txt", to: "b.txt", overwrite: true });
  });

  it("rejects traversal paths on move before any request", async () => {
    const { client, calls } = createTestClient();

    await assert.rejects(
      () => client.storage.from("documentos").move("a.txt", "../escape.txt"),
      (error) => error.code === "INVALID_ARGUMENT"
    );
    await assert.rejects(
      () => client.storage.from("documentos").move("carpeta/../a.txt", "b.txt"),
      (error) => error.code === "INVALID_ARGUMENT"
    );
    assert.equal(calls.length, 0);
  });

  it("creates signed urls via POST /signed/{path} as absolute urls", async () => {
    const { client, calls } = createTestClient({
      handler: () => jsonResponse({ data: { url: "/storage/v1/documentos/notas/hola.txt?expires=1&signature=abc" } })
    });

    const result = await client.storage.from("documentos").createSignedUrl("notas/hola.txt", { expiresIn: 600 });

    assert.equal(
      result.data.url,
      "http://localhost:5080/storage/v1/documentos/notas/hola.txt?expires=1&signature=abc"
    );
    const call = firstCall(calls);
    assert.equal(call.method, "POST");
    assert.ok(call.url.endsWith("/storage/v1/documentos/signed/notas/hola.txt?expiresIn=600"), call.url);
  });

  it("rejects invalid bucket names and traversal paths before any request", async () => {
    const { client, calls } = createTestClient();

    assert.throws(
      () => client.storage.from("Mi Bucket!"),
      (error) => error.code === "INVALID_ARGUMENT"
    );
    await assert.rejects(
      () => client.storage.from("documentos").upload("../escape.txt", "x"),
      (error) => error.code === "INVALID_ARGUMENT"
    );
    await assert.rejects(
      () => client.storage.from("documentos").upload("carpeta/../escape.txt", "x"),
      (error) => error.code === "INVALID_ARGUMENT"
    );
    assert.equal(calls.length, 0);
  });

  it("encodes each path segment without flattening slashes", async () => {
    const { client, calls } = createTestClient({
      handler: () => jsonResponse({ data: [STORED_OBJECT] })
    });

    await client.storage.from("documentos").list();
    await client.storage.from("documentos").download("mi carpeta/archivo final.txt");

    assert.ok(calls[1].url.endsWith("/storage/v1/documentos/mi%20carpeta/archivo%20final.txt"), calls[1].url);
  });
});
