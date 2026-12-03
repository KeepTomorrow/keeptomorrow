import { env } from "cloudflare:workers";
import { describe, expect, it } from "vitest";
import { call, request } from "./helpers";

const APP_MANIFEST = `keeptomorrow-app 1\nversionCode 3\nversionName 1.0.0-beta.2\nfile KeepTomorrow-3.apk\nsize 3\nsha256 ${"ab".repeat(32)}\n`;

describe("stats", () => {
  it("returns empty list stats and zero downloads before anything is uploaded", async () => {
    const response = await request("/api/stats");
    expect(response.status).toBe(200);
    expect(response.headers.get("Cache-Control")).toBe("public, max-age=60");
    expect(await response.json()).toEqual({ blocked: null, added: null, updatedAt: null, downloads: 0 });
  });

  it("reads list counts from v1/stats.json without exposing history", async () => {
    await env.LISTS.put(
      "v1/stats.json",
      JSON.stringify({
        blocked: 771582,
        added: 42,
        updatedAt: "2026-12-03T12:00:00Z",
        history: [{ at: "2026-12-01T00:00:00Z", blocked: 771540 }],
      }),
    );
    const { status, body } = await call("GET", "/api/stats");
    expect(status).toBe(200);
    expect(body).toEqual({ blocked: 771582, added: 42, updatedAt: "2026-12-03T12:00:00Z", downloads: 0 });
  });

  it("falls back to v1/manifest's version timestamp when stats.json is missing or invalid", async () => {
    await env.LISTS.put("v1/manifest", "keeptomorrow-lists 1\nversion 202612010930\n");
    expect((await call("GET", "/api/stats")).body).toEqual({
      blocked: null,
      added: null,
      updatedAt: "2026-12-01T09:30:00Z",
      downloads: 0,
    });

    await env.LISTS.put("v1/stats.json", "{not json");
    expect((await call("GET", "/api/stats")).body).toEqual({
      blocked: null,
      added: null,
      updatedAt: "2026-12-01T09:30:00Z",
      downloads: 0,
    });
  });

  it("counts successful /download redirects and ignores 404s", async () => {
    expect((await request("/download", { redirect: "manual" })).status).toBe(404);
    expect((await call("GET", "/api/stats")).body.downloads).toBe(0);

    await env.LISTS.put("app/v1/manifest", APP_MANIFEST);
    expect((await request("/download", { redirect: "manual" })).status).toBe(302);
    expect((await request("/download", { redirect: "manual" })).status).toBe(302);
    expect((await request("/download", { method: "POST", redirect: "manual" })).status).toBe(404);
    expect((await call("GET", "/api/stats")).body.downloads).toBe(2);
  });

  it("rejects non-GET requests", async () => {
    expect((await call("POST", "/api/stats", {})).status).toBe(404);
  });
});
