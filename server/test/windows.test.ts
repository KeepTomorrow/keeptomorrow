import { env } from "cloudflare:workers";
import { beforeEach, describe, expect, it } from "vitest";
import { request } from "./helpers";

const MANIFEST = `keeptomorrow-windows 1\nversion 1.0.0\nfile KeepTomorrow-1.0.0-setup.exe\nsize 3\nsha256 ${"ab".repeat(32)}\n`;
const SIGNATURE = new Uint8Array(64).fill(1);

describe("Windows updates", () => {
  beforeEach(async () => {
    await env.LISTS.put("windows/v1/manifest", MANIFEST);
    await env.LISTS.put("windows/v1/manifest.sig", SIGNATURE);
    await env.LISTS.put("windows/v1/KeepTomorrow-1.0.0-setup.exe", new Uint8Array([1, 2, 3]));
  });

  it("serves the manifest and its signature with a short cache", async () => {
    const manifest = await request("/windows/v1/manifest");
    expect(await manifest.text()).toBe(MANIFEST);
    expect(manifest.headers.get("Content-Type")).toBe("text/plain; charset=utf-8");
    expect(manifest.headers.get("Cache-Control")).toBe("public, max-age=300");
    const signature = await request("/windows/v1/manifest.sig");
    expect(new Uint8Array(await signature.arrayBuffer())).toEqual(SIGNATURE);
    expect(signature.headers.get("Cache-Control")).toBe("public, max-age=300");
  });

  it("serves setups for good", async () => {
    const response = await request("/windows/v1/KeepTomorrow-1.0.0-setup.exe");
    expect(new Uint8Array(await response.arrayBuffer())).toEqual(new Uint8Array([1, 2, 3]));
    expect(response.headers.get("Content-Type")).toBe("application/octet-stream");
    expect(response.headers.get("Cache-Control")).toBe("public, max-age=31536000, immutable");
  });

  it("answers 404 for anything else", async () => {
    const paths = [
      "/windows/v1/",
      "/windows/",
      "/windows/v1/KeepTomorrow-1.0-setup.exe",
      "/windows/v1/KeepTomorrow-1.0.0.exe",
      "/windows/v1/keeptomorrow-1.0.0-setup.exe",
      "/windows/v1/KeepTomorrow-1.0.0-setup.exe/",
      "/windows/v2/manifest",
      "/app/v1/KeepTomorrow-1.0.0-setup.exe",
    ];
    for (const path of paths) expect((await request(path)).status, path).toBe(404);
    expect((await request("/windows/v1/manifest", { method: "POST", body: "x" })).status).toBe(404);
  });
});
