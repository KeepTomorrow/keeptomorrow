import type { Env } from "./env";
import { hex, HttpError, json } from "./http";

const SIGNATURE_TOLERANCE_SECONDS = 300;
const MAX_DISPLAY_NAME = 40;

interface SupporterRow {
  display_name: string | null;
  amount_cents: number;
  currency: string;
  created_at: number;
}

interface CustomField {
  key?: string;
  text?: { value?: string | null };
}

interface StripeEvent {
  type?: string;
  created?: number;
  data?: {
    object?: {
      id?: string;
      payment_status?: string;
      amount_total?: number;
      currency?: string;
      custom_fields?: CustomField[];
    };
  };
}

export async function listSupporters(env: Env): Promise<Response> {
  const totals = await env.DB.prepare(
    "SELECT COALESCE(SUM(CASE WHEN currency = 'eur' THEN amount_cents ELSE 0 END), 0) AS total_cents, COUNT(*) AS count FROM supporters"
  ).first<{ total_cents: number; count: number }>();

  const rows = await env.DB.prepare(
    "SELECT display_name, amount_cents, currency, created_at FROM supporters ORDER BY created_at DESC LIMIT 100"
  ).all<SupporterRow>();

  return Response.json(
    {
      total_cents: totals?.total_cents ?? 0,
      currency: "eur",
      count: totals?.count ?? 0,
      supporters: (rows.results ?? []).map((row) => ({
        name: row.display_name || "Anonymous",
        amount_cents: row.amount_cents,
        currency: row.currency,
        created_at: row.created_at,
      })),
    },
    { headers: { "Cache-Control": "public, max-age=30" } }
  );
}

export async function stripeWebhook(request: Request, env: Env): Promise<Response> {
  if (!env.STRIPE_WEBHOOK_SECRET) throw new HttpError(503, "webhook not configured");
  const signature = request.headers.get("stripe-signature");
  if (!signature) throw new HttpError(400, "missing signature");

  const rawBody = await request.text();
  const valid = await verifyStripeSignature(rawBody, signature, env.STRIPE_WEBHOOK_SECRET, Math.floor(Date.now() / 1000));
  if (!valid) throw new HttpError(400, "invalid signature");

  let event: StripeEvent;
  try {
    event = JSON.parse(rawBody) as StripeEvent;
  } catch {
    throw new HttpError(400, "invalid json");
  }

  if (event.type !== "checkout.session.completed") {
    return json({ received: true });
  }

  const session = event.data?.object;
  if (!session?.id || session.payment_status !== "paid" || typeof session.amount_total !== "number" || session.amount_total <= 0) {
    return json({ received: true });
  }

  // Strictly anonymous by default: only accept an explicit optional custom field for public display.
  // Never read customer_details.name or customer_details.email.
  const displayName = extractPublicName(session.custom_fields);
  const currency = typeof session.currency === "string" && /^[a-z]{3}$/i.test(session.currency)
    ? session.currency.toLowerCase()
    : "eur";
  const createdAt = typeof event.created === "number" && event.created > 0
    ? Math.floor(event.created)
    : Math.floor(Date.now() / 1000);

  await env.DB.prepare(
    "INSERT OR IGNORE INTO supporters (id, display_name, amount_cents, currency, created_at) VALUES (?, ?, ?, ?, ?)"
  )
    .bind(session.id, displayName, Math.floor(session.amount_total), currency, createdAt)
    .run();

  return json({ received: true });
}

export function extractPublicName(fields?: CustomField[]): string | null {
  if (!Array.isArray(fields)) return null;
  for (const field of fields) {
    const key = (field.key ?? "").toLowerCase();
    if (!key.includes("name") && !key.includes("public") && !key.includes("supporter")) continue;
    const raw = field.text?.value;
    if (typeof raw !== "string") continue;
    const cleaned = sanitizeDisplayName(raw);
    if (cleaned) return cleaned;
  }
  return null;
}

export function sanitizeDisplayName(raw: string): string | null {
  const collapsed = raw.replace(/[\u0000-\u001f\u007f<>]/g, "").replace(/\s+/g, " ").trim();
  if (!collapsed) return null;
  if (/^anon(ymous)?$/i.test(collapsed)) return null;
  if (/https?:\/\/|www\./i.test(collapsed)) return null;
  return collapsed.slice(0, MAX_DISPLAY_NAME);
}

export async function verifyStripeSignature(
  payload: string,
  header: string,
  secret: string,
  nowSeconds: number
): Promise<boolean> {
  const parts = header.split(",").map((p) => p.trim());
  let timestamp = 0;
  const signatures: string[] = [];
  for (const part of parts) {
    const eq = part.indexOf("=");
    if (eq === -1) continue;
    const k = part.slice(0, eq);
    const v = part.slice(eq + 1);
    if (k === "t") timestamp = Number(v);
    else if (k === "v1" && /^[0-9a-f]{64}$/i.test(v)) signatures.push(v.toLowerCase());
  }
  if (!Number.isFinite(timestamp) || timestamp <= 0 || signatures.length === 0) return false;
  if (Math.abs(nowSeconds - timestamp) > SIGNATURE_TOLERANCE_SECONDS) return false;

  const expected = await hmacSha256Hex(secret, `${timestamp}.${payload}`);
  return signatures.some((sig) => constantTimeEqual(sig, expected));
}

export async function hmacSha256Hex(secret: string, message: string): Promise<string> {
  const enc = new TextEncoder();
  const key = await crypto.subtle.importKey("raw", enc.encode(secret), { name: "HMAC", hash: "SHA-256" }, false, ["sign"]);
  return hex(await crypto.subtle.sign("HMAC", key, enc.encode(message)));
}

function constantTimeEqual(a: string, b: string): boolean {
  if (a.length !== b.length) return false;
  let diff = 0;
  for (let i = 0; i < a.length; i++) diff |= a.charCodeAt(i) ^ b.charCodeAt(i);
  return diff === 0;
}
