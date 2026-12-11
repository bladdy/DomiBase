import type { APIRoute } from "astro";
import { downloadStorageObject } from "../../lib/domibase";

/**
 * Download demo: streams the SDK Blob back as an attachment. The API key and the
 * demo access token never leave the server.
 */
export const GET: APIRoute = async ({ url }) => {
  const path = url.searchParams.get("path") ?? "";
  if (!path || path.includes("..")) {
    return new Response("Objeto no válido.", { status: 400 });
  }

  const result = await downloadStorageObject(path);
  if (result.error || !result.data) {
    return new Response(result.error?.message ?? "Objeto no encontrado.", {
      status: result.error?.status ?? 404
    });
  }

  const bytes = await result.data.arrayBuffer();
  const fileName = path.split("/").pop() ?? path;
  return new Response(bytes, {
    headers: {
      "Content-Type": result.data.type || "application/octet-stream",
      "Content-Disposition": `attachment; filename="${fileName.replaceAll('"', "")}"`,
      "Cache-Control": "no-store"
    }
  });
};
