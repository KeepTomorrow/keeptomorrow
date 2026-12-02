export const DAY = 24 * 60 * 60 * 1000;

export type Body = Record<string, unknown>;

/** An API error, answered as {"error": message} plus any extra fields. */
export class HttpError extends Error {
  constructor(
    readonly status: number,
    message: string,
    readonly extra: Body = {},
  ) {
    super(message);
  }
}

export const json = (body: unknown, status = 200) =>
  Response.json(body, { status, headers: { "Cache-Control": "no-store" } });

export const ok = () => json({ ok: true });

/** The request's body: a small JSON object, or {} if it's empty. */
export async function readJson(request: Request): Promise<Body> {
  // Read up to 4 KB only, so a huge body is never held in memory.
  const decoder = new TextDecoder();
  let text = "";
  let size = 0;
  for await (const chunk of request.body ?? []) {
    size += chunk.byteLength;
    if (size > 4096) throw new HttpError(413, "body too large");
    text += decoder.decode(chunk, { stream: true });
  }
  text += decoder.decode();
  let value: unknown;
  try {
    value = JSON.parse(text || "{}");
  } catch {
    throw new HttpError(400, "body must be JSON");
  }
  if (typeof value !== "object" || value === null || Array.isArray(value)) {
    throw new HttpError(400, "body must be a JSON object");
  }
  return value as Body;
}

export function oneOf<T extends string>(value: unknown, options: readonly T[], field: string): T {
  if (!options.includes(value as T)) throw new HttpError(400, `${field} must be one of: ${options.join(", ")}`);
  return value as T;
}

export const hex = (bytes: ArrayBuffer | Uint8Array) =>
  Array.from(new Uint8Array(bytes), (b) => b.toString(16).padStart(2, "0")).join("");

/** 256 random bits as 64 hex characters, for device secrets and link tokens. */
export const randomToken = () => hex(crypto.getRandomValues(new Uint8Array(32)));

export const sha256 = async (text: string) =>
  hex(await crypto.subtle.digest("SHA-256", new TextEncoder().encode(text)));

export const iso = (ms: number | null) => (ms === null ? null : new Date(ms).toISOString());
