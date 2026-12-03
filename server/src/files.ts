import type { Env } from "./env";

// What scripts/publish-lists.sh, publish-app.sh and publish-windows.ps1 upload, by URL and R2 folder.
const FOLDERS: [RegExp, string][] = [
  [/^\/lists\/v1\/(manifest|manifest\.sig|[0-9a-f]{64})$/, "v1/"],
  [/^\/app\/v1\/(manifest|KeepTomorrow-[0-9]+\.apk)$/, "app/v1/"],
  [/^\/windows\/v1\/(manifest|manifest\.sig|KeepTomorrow-[0-9]+\.[0-9]+\.[0-9]+-setup\.exe)$/, "windows/v1/"],
];

const notFound = () => new Response("Not found", { status: 404 });

function contentType(name: string) {
  if (name === "manifest") return "text/plain; charset=utf-8";
  if (name.endsWith(".apk")) return "application/vnd.android.package-archive";
  return "application/octet-stream";
}

/** GET/HEAD /lists/v1/<file>, /app/v1/<file> and /windows/v1/<file>, from R2. */
export async function files(request: Request, env: Env, path: string) {
  if (request.method !== "GET" && request.method !== "HEAD") return notFound();
  for (const [pattern, folder] of FOLDERS) {
    const name = pattern.exec(path)?.[1];
    if (name) return serve(request, env, folder, name);
  }
  return notFound();
}

/** GET /download: redirects to the APK the app manifest names, and counts the download. */
export async function download(request: Request, env: Env) {
  const manifest = request.method === "GET" && (await env.LISTS.get("app/v1/manifest"));
  const file = manifest && /^file (KeepTomorrow-[0-9]+\.apk)$/m.exec(await manifest.text())?.[1];
  if (!file) return notFound();
  await env.DB.prepare(
    `INSERT INTO counters (name, value) VALUES ('downloads', 1)
     ON CONFLICT (name) DO UPDATE SET value = value + 1`,
  ).run();
  // no-store so each click reaches the worker and counts; the APK itself is cached for a year.
  const headers = { Location: new URL(`/app/v1/${file}`, request.url).href, "Cache-Control": "no-store" };
  return new Response(null, { status: 302, headers });
}

async function serve(request: Request, env: Env, folder: string, name: string) {
  const object = await env.LISTS.get(folder + name, { onlyIf: request.headers });
  if (!object) return notFound();
  const headers = new Headers({
    "Content-Type": contentType(name),
    // Manifests change with every publish. List files are named by their hash, APKs and installers by their version, so they never change.
    "Cache-Control": name.startsWith("manifest") ? "public, max-age=300" : "public, max-age=31536000, immutable",
    "Content-Length": String(object.size),
    ETag: object.httpEtag,
  });
  // Without a body, the request's If-None-Match already matched.
  if (!("body" in object)) return new Response(null, { status: 304, headers });
  if (request.method === "HEAD") {
    await object.body.cancel();
    return new Response(null, { headers });
  }
  return new Response(object.body, { headers });
}
