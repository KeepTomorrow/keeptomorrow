import { env } from "cloudflare:workers";
import { beforeEach, describe, expect, it } from "vitest";
import { request, SITE } from "./helpers";

const MANIFEST = `keeptomorrow-app 1\nversionCode 2\nversionName 1.0.0-beta.1\nfile KeepTomorrow-2.apk\nsize 3\nsha256 ${"ab".repeat(32)}\n`;

describe("app updates", () => {
  beforeEach(async () => {
    await env.LISTS.put("app/v1/manifest", MANIFEST);
    await env.LISTS.put("app/v1/KeepTomorrow-2.apk", new Uint8Array([1, 2, 3]));
    await env.LISTS.put("v1/manifest", "keeptomorrow-lists 1\n");
  });

  it("serves the manifest with a short cache", async () => {
    const response = await request("/app/v1/manifest");
    expect(response.status).toBe(200);
    expect(await response.text()).toBe(MANIFEST);
    expect(response.headers.get("Content-Type")).toBe("text/plain; charset=utf-8");
    expect(response.headers.get("Cache-Control")).toBe("public, max-age=300");
  });

  it("serves APKs for good, as APKs", async () => {
    const response = await request("/app/v1/KeepTomorrow-2.apk");
    expect(new Uint8Array(await response.arrayBuffer())).toEqual(new Uint8Array([1, 2, 3]));
    expect(response.headers.get("Content-Type")).toBe("application/vnd.android.package-archive");
    expect(response.headers.get("Cache-Control")).toBe("public, max-age=31536000, immutable");

    const head = await request("/app/v1/KeepTomorrow-2.apk", { method: "HEAD" });
    expect(head.status).toBe(200);
    expect(head.headers.get("Content-Type")).toBe("application/vnd.android.package-archive");
    expect(head.headers.get("Content-Length")).toBe("3");
    expect((await head.arrayBuffer()).byteLength).toBe(0);
  });

  it("answers 304 when the client already has the file", async () => {
    const etag = (await request("/app/v1/KeepTomorrow-2.apk")).headers.get("ETag")!;
    const response = await request("/app/v1/KeepTomorrow-2.apk", { headers: { "If-None-Match": etag } });
    expect(response.status).toBe(304);
  });

  it("redirects /download to the APK the manifest names without caching the redirect", async () => {
    const response = await request("/download", { redirect: "manual" });
    expect(response.status).toBe(302);
    expect(response.headers.get("Location")).toBe(`${SITE}/app/v1/KeepTomorrow-2.apk`);
    expect(response.headers.get("Cache-Control")).toBe("no-store");
    await env.LISTS.put("app/v1/manifest", MANIFEST.replaceAll("-2.apk", "-3.apk"));
    expect((await request("/download", { redirect: "manual" })).headers.get("Location")).toBe(`${SITE}/app/v1/KeepTomorrow-3.apk`);
  });

  it("answers 404 for /download without a manifest", async () => {
    await env.LISTS.delete("app/v1/manifest");
    expect((await request("/download", { redirect: "manual" })).status).toBe(404);
  });

  it("answers 404 for anything else, and keeps lists and app apart", async () => {
    const paths = [
      "/app/v1/",
      "/app/",
      "/app",
      "/app/v1/KeepTomorrow-3.apk",
      "/app/v1/KeepTomorrow-.apk",
      "/app/v1/keeptomorrow-2.apk",
      "/app/v1/KeepTomorrow-2.apk/",
      "/app/v1/manifest.sig",
      "/app/v2/manifest",
      "/lists/v1/KeepTomorrow-2.apk",
    ];
    for (const path of paths) expect((await request(path)).status, path).toBe(404);
    expect((await request("/app/v1/manifest", { method: "POST", body: "x" })).status).toBe(404);
    expect(await (await request("/lists/v1/manifest")).text()).toBe("keeptomorrow-lists 1\n");
  });
});
