import { env } from "cloudflare:workers";
import { describe, expect, it } from "vitest";
import { request } from "./helpers";

const bytes = new Uint8Array([77, 90, 1, 2]);
const encoder = new TextEncoder();
const cases = [
  ["windows", "KeepTomorrow-1.0.0-setup.exe"],
  ["phone-setup", "KeepTomorrow-Phone-Setup-1.0.0.exe"],
] as const;

async function publish(channel: string, file: string, edit = (text: string) => text, checksum = false) {
  const hash = await crypto.subtle.digest("SHA-256", bytes);
  const hex = Array.from(new Uint8Array(hash), b => b.toString(16).padStart(2, "0")).join("");
  const manifest = edit(`keeptomorrow-${channel} 1\nversion 1.0.0\nfile ${file}\nsize ${bytes.length}\nsha256 ${hex}\n`);
  const privateKey = await crypto.subtle.importKey("pkcs8", Uint8Array.from(atob(env.TEST_RELEASE_SIGNING_KEY), c => c.charCodeAt(0)), "Ed25519", false, ["sign"]);
  const folder = channel + "/v1/";
  await env.LISTS.put(folder + file, bytes, checksum ? { sha256: hash } : {});
  await env.LISTS.put(folder + "manifest.sig", await crypto.subtle.sign("Ed25519", privateKey, encoder.encode(manifest)));
  await env.LISTS.put(folder + "manifest", manifest);
}

describe.each(cases)("%s public download", (channel, file) => {
  const route = "/download/" + channel;
  const folder = channel + "/v1/";
  const probe = () => request(route, { method: "HEAD" });

  it("only offers a complete, verified release with its own filename", async () => {
    expect((await probe()).status).toBe(404);
    await publish(channel, file, undefined, true);
    const head = await probe();
    expect(head.status).toBe(200);
    expect(await head.text()).toBe("");
    const get = await request(route);
    expect(get.headers.get("Content-Disposition")).toBe(`attachment; filename="${file}"`);
    expect(get.headers.get("Cache-Control")).toBe("no-store");
    expect(get.headers.get("Content-Type")).toBe("application/octet-stream");
    expect(new Uint8Array(await get.arrayBuffer())).toEqual(bytes);
    expect((await request(route, { method: "POST" })).status).toBe(404);
    await env.LISTS.delete(folder + file);
    expect((await probe()).status).toBe(404);
  });

  it("rejects incomplete or damaged signatures, manifests and same-size replacement binaries", async () => {
    await publish(channel, file);
    expect((await probe()).status).toBe(200); // No R2 checksum: verifies the binary stream.
    await env.LISTS.put(folder + file, new Uint8Array([77, 90, 3, 4]));
    expect((await probe()).status).toBe(404);
    await publish(channel, file, text => text.replace("version 1.0.0", "version 1.0.1"));
    expect((await request(route)).status).toBe(404);
    await publish(channel, file);
    await env.LISTS.put(folder + "manifest.sig", new Uint8Array(64));
    expect((await probe()).status).toBe(404);
    await env.LISTS.delete(folder + "manifest.sig");
    expect((await request(route)).status).toBe(404);
  });
});
