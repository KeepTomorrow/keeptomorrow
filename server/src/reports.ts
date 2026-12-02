import type { Env } from "./env";
import { HttpError, ok, type Body } from "./http";

// Underscores pass like in the apps' list parsing. The top-level label must start with a letter, which rules out IP addresses.
const LABEL = /^[a-z0-9_]([a-z0-9_-]{0,61}[a-z0-9_])?$/;
const TOP_LEVEL = /^[a-z][a-z0-9-]*[a-z0-9]$/;

/** A plain lowercase domain name such as "example.com": no scheme, port, path or IP address. */
function isDomain(value: unknown): value is string {
  if (typeof value !== "string" || value.length > 253) return false;
  const labels = value.split(".");
  return labels.length > 1 && labels.every((label) => LABEL.test(label)) && TOP_LEVEL.test(labels[labels.length - 1]);
}

/** POST /api/report: {"domain"}, a wrongly blocked site. Only the domain is kept, never who sent it. */
export async function report(env: Env, body: Body) {
  if (!isDomain(body.domain)) throw new HttpError(400, "invalid domain");
  await env.DB.prepare(
    `INSERT INTO reports (domain, count, first_at, last_at) VALUES (?1, 1, ?2, ?2)
     ON CONFLICT (domain) DO UPDATE SET count = count + 1, last_at = ?2`,
  )
    .bind(body.domain, Date.now())
    .run();
  return ok();
}
