import type { Env } from "./env";

interface ListStats {
  blocked: number | null;
  added: number | null;
  updatedAt: string | null;
}

/** Parses "version YYYYMMDDHHMM" from a list manifest into an ISO timestamp. */
function versionTime(manifest: string): string | null {
  const m = /^version (\d{4})(\d{2})(\d{2})(\d{2})(\d{2})$/m.exec(manifest);
  return m ? `${m[1]}-${m[2]}-${m[3]}T${m[4]}:${m[5]}:00Z` : null;
}

async function listStats(env: Env): Promise<ListStats> {
  const object = await env.LISTS.get("v1/stats.json");
  if (object) {
    try {
      const data = (await object.json()) as Record<string, unknown>;
      return {
        blocked: typeof data.blocked === "number" ? data.blocked : null,
        added: typeof data.added === "number" ? data.added : null,
        updatedAt: typeof data.updatedAt === "string" ? data.updatedAt : null,
      };
    } catch {
      // Fall back to the manifest's timestamp if stats.json is damaged.
    }
  }
  const manifest = await env.LISTS.get("v1/manifest");
  return { blocked: null, added: null, updatedAt: manifest ? versionTime(await manifest.text()) : null };
}

/** GET /api/stats: live blocklist counts from R2 and the anonymous download count from D1. */
export async function stats(env: Env) {
  const [lists, row] = await Promise.all([
    listStats(env),
    env.DB.prepare("SELECT value FROM counters WHERE name = 'downloads'").first<{ value: number }>(),
  ]);
  return Response.json(
    { ...lists, downloads: row?.value ?? 0 },
    { headers: { "Cache-Control": "public, max-age=60" } },
  );
}
