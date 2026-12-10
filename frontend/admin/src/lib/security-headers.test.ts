import { describe, expect, it } from "vitest";
import type { ConfigEnv, Plugin, UserConfig } from "vite";
import config from "../../vite.config";

const env: ConfigEnv = {
  command: "serve",
  mode: "production",
  isSsrBuild: false,
  isPreview: false
};

const resolved = (config as (environment: ConfigEnv) => UserConfig)(env);

/**
 * `frame-ancestors` is ignored inside a `<meta http-equiv="Content-Security-Policy">`
 * tag, so the panel must send it as a real HTTP header. These assertions protect the
 * dev server and `vite preview` (the command the container runs) from losing it.
 */
describe("admin security headers", () => {
  it.each(["server", "preview"] as const)("%s sends anti-framing headers", (key) => {
    const headers = resolved[key]?.headers;

    expect(headers).toMatchObject({
      "Content-Security-Policy": "frame-ancestors 'none'",
      "X-Frame-Options": "DENY",
      "X-Content-Type-Options": "nosniff",
      "Referrer-Policy": "no-referrer"
    });
  });

  it("keeps frame-ancestors out of the meta CSP that browsers ignore for that directive", () => {
    const plugin = (resolved.plugins ?? []).find(
      (candidate): candidate is Plugin =>
        typeof candidate === "object" && candidate !== null && "name" in candidate && candidate.name === "domibase-admin-csp"
    );
    const hook = plugin?.transformIndexHtml;
    const handler =
      typeof hook === "function"
        ? hook
        : typeof hook === "object" && hook !== null && "handler" in hook
          ? hook.handler
          : undefined;

    expect(typeof handler).toBe("function");

    const html = (handler as (indexHtml: string) => string)(
      "<!doctype html><html><head></head><body></body></html>"
    );

    expect(html).toContain('http-equiv="Content-Security-Policy"');
    expect(html).toContain("default-src 'self'");
    expect(html).not.toContain("frame-ancestors");
  });
});
