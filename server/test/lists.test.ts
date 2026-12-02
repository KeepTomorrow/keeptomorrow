import { env } from "cloudflare:workers";
import { beforeEach, describe, expect, it } from "vitest";
import { request } from "./helpers";

const HASH = "ab".repeat(32);
const MANIFEST = `keeptomorrow-lists 1\nversion 7\n${HASH} 3 blocklist/own-gambling.hashes\n`;

describe("lists", () => {
  beforeEach(async () => {
    await env.LISTS.put("v1/manifest", MANIFEST);
    await env.LISTS.put("v1/manifest.sig", new Uint8Array(64).fill(1));
    await env.LISTS.put(`v1/${HASH}`, new Uint8Array([1, 2, 3]));
  });

  it("serves the manifest with a short cache", async () => {
    const response = await request("/lists/v1/manifest");
    expect(response.status).toBe(200);
    expect(await response.text()).toBe(MANIFEST);
    expect(response.headers.get("Content-Type")).toBe("text/plain; charset=utf-8");
    expect(response.headers.get("Cache-Control")).toBe("public, max-age=300");
    expect(response.headers.get("ETag")).toBeTruthy();
  });

  it("serves the signature with a short cache, and list files for good", async () => {
    const signature = await request("/lists/v1/manifest.sig");
    expect(new Uint8Array(await signature.arrayBuffer())).toEqual(new Uint8Array(64).fill(1));
    expect(signature.headers.get("Content-Type")).toBe("application/octet-stream");
    expect(signature.headers.get("Cache-Control")).toBe("public, max-age=300");

    const file = await request(`/lists/v1/${HASH}`);
    expect(new Uint8Array(await file.arrayBuffer())).toEqual(new Uint8Array([1, 2, 3]));
    expect(file.headers.get("Content-Type")).toBe("application/octet-stream");
    expect(file.headers.get("Cache-Control")).toBe("public, max-age=31536000, immutable");
  });

  it("answers 304 when the client already has the file", async () => {
    const etag = (await request("/lists/v1/manifest")).headers.get("ETag")!;
    const response = await request("/lists/v1/manifest", { headers: { "If-None-Match": etag } });
    expect(response.status).toBe(304);
  });

  it("answers 404 for anything else, and never lists the bucket", async () => {
    const paths = [
      "/lists/v1/",
      "/lists/v1",
      "/lists/",
      "/lists/v1/other",
      "/lists/v1/MANIFEST",
      "/lists/v1/manifest/",
      `/lists/v1/${"cd".repeat(32)}`,
      "/lists/v2/manifest",
      "/lists/v1/manifest.sig.old",
    ];
    for (const path of paths) expect((await request(path)).status, path).toBe(404);
    expect((await request("/lists/v1/manifest", { method: "POST", body: "x" })).status).toBe(404);
  });
});
