import type { Env } from "./env";

// What scripts/publish-lists.sh and scripts/publish-app.sh upload, by URL and R2 folder.
const FOLDERS: [RegExp, string][] = [
  [/^\/lists\/v1\/(manifest|manifest\.sig|[0-9a-f]{64})$/, "v1/"],
  [/^\/app\/v1\/(manifest|KeepTomorrow-[0-9]+\.apk)$/, "app/v1/"],
];

const notFound = () => new Response("Not found", { status: 404 });

function contentType(name: string) {
  if (name === "manifest") return "text/plain; charset=utf-8";
  if (name.endsWith(".apk")) return "application/vnd.android.package-archive";
  return "application/octet-stream";
}

/** GET /lists/v1/<file> and /app/v1/<file>, from R2. */
export async function files(request: Request, env: Env, path: string) {
  if (request.method !== "GET") return notFound();
  for (const [pattern, folder] of FOLDERS) {
    const name = pattern.exec(path)?.[1];
    if (name) return serve(request, env, folder, name);
  }
  return notFound();
}

/** GET /download: the website's link, redirected to the APK the app manifest names, so it never needs editing. */
export async function download(request: Request, env: Env) {
  const manifest = request.method === "GET" && (await env.LISTS.get("app/v1/manifest"));
  const file = manifest && /^file (KeepTomorrow-[0-9]+\.apk)$/m.exec(await manifest.text())?.[1];
  if (!file) return notFound();
  const headers = { Location: new URL(`/app/v1/${file}`, request.url).href, "Cache-Control": "public, max-age=300" };
  return new Response(null, { status: 302, headers });
}

async function serve(request: Request, env: Env, folder: string, name: string) {
  const object = await env.LISTS.get(folder + name, { onlyIf: request.headers });
  if (!object) return notFound();
  const headers = new Headers({
    "Content-Type": contentType(name),
    // Manifests change with every publish. List files are named by their hash and APKs by their version, so they never change.
    "Cache-Control": name.startsWith("manifest") ? "public, max-age=300" : "public, max-age=31536000, immutable",
    ETag: object.httpEtag,
  });
  // Without a body, the request's If-None-Match already matched.
  return "body" in object ? new Response(object.body, { headers }) : new Response(null, { status: 304, headers });
}
