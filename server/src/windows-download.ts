import type { Env } from "./env";

type Channel = "windows" | "phone-setup";
const unavailable = () => new Response(null, { status: 404, headers: { "Cache-Control": "no-store" } });
const hex = (bytes: ArrayBuffer) => Array.from(new Uint8Array(bytes), x => x.toString(16).padStart(2, "0")).join("");

// Wrangler uploads may lack a SHA-256 checksum. Hash the stream once per immutable R2 object version.
async function matchesHash(env: Env, file: R2Object, sha256: string) {
  if (file.checksums.sha256) return hex(file.checksums.sha256) === sha256;
  const key = new Request(new URL(`/.verified-release/${file.key}/${file.version}`, env.SITE_URL));
  const cached = await caches.default.match(key);
  if (cached) return (await cached.text()) === sha256;
  const object = await env.LISTS.get(file.key);
  if (!object || object.version !== file.version) return false;
  const digest = new crypto.DigestStream("SHA-256");
  await object.body.pipeTo(digest);
  const actual = hex(await digest.digest);
  await caches.default.put(key, new Response(actual, { headers: { "Cache-Control": "public, max-age=86400" } }));
  return actual === sha256;
}

async function release(env: Env, channel: Channel) {
  const folder = `${channel}/v1/`;
  const [manifest, signature] = await Promise.all([
    env.LISTS.get(folder + "manifest"), env.LISTS.get(folder + "manifest.sig"),
  ]);
  if (!manifest || manifest.size > 4096 || signature?.size !== 64) return;
  const bytes = await manifest.arrayBuffer();
  const key = Uint8Array.from(atob(env.WINDOWS_RELEASE_PUBLIC_KEY), c => c.charCodeAt(0));
  const publicKey = await crypto.subtle.importKey("raw", key, "Ed25519", false, ["verify"]);
  if (!await crypto.subtle.verify("Ed25519", publicKey, await signature.arrayBuffer(), bytes)) return;

  const lines = new TextDecoder().decode(bytes).trimEnd().split(/\r?\n/);
  if (lines.length !== 5 || lines[0] !== `keeptomorrow-${channel} 1`) return;
  const version = /^version ([0-9]+\.[0-9]+\.[0-9]+)$/.exec(lines[1])?.[1];
  if (!version) return;
  const file = channel === "windows" ? `KeepTomorrow-${version}-setup.exe` : `KeepTomorrow-Phone-Setup-${version}.exe`;
  const size = Number(/^size ([1-9][0-9]*)$/.exec(lines[3])?.[1]);
  const sha256 = /^sha256 ([a-f0-9]{64})$/.exec(lines[4])?.[1];
  if (lines[2] !== "file " + file || !(size > 0 && size <= 512 * 1024 * 1024) || !sha256) return;
  const object = await env.LISTS.head(folder + file);
  if (object?.size === size && await matchesHash(env, object, sha256)) return { file, object };
}

/** HEAD probes availability. GET downloads the same verified object under its versioned filename. */
export async function windowsDownload(request: Request, env: Env, channel: Channel) {
  if (request.method !== "HEAD" && request.method !== "GET") return unavailable();
  const current = await release(env, channel);
  if (!current) return unavailable();
  const headers = {
    "Cache-Control": "no-store",
    "Content-Type": "application/octet-stream",
    "Content-Disposition": `attachment; filename="${current.file}"`,
    "Content-Length": String(current.object.size),
  };
  if (request.method === "HEAD") return new Response(null, { headers });
  const download = await env.LISTS.get(current.object.key);
  if (download?.version !== current.object.version) return unavailable();
  return new Response(download.body, { headers });
}
