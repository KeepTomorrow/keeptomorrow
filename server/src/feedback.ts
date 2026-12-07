import { send } from "./email";
import type { Env } from "./env";
import { DAY, HttpError, ok, oneOf, type Body } from "./http";

const KINDS = ["feedback", "feature", "bug", "site"] as const;
const MAX_MESSAGE = 1500;
const MIN_MESSAGE = 5;
const DAILY_LIMIT = 50;
const EMAIL_RE = /^[^@\s]+@[^@\s]+\.[^@\s]+$/;
const INBOX = "hello@keeptomorrow.app";

const KIND_LABELS: Record<(typeof KINDS)[number], string> = {
  feedback: "General feedback",
  feature: "Feature request",
  bug: "Bug report",
  site: "Site report",
};

/** POST /api/feedback: {"kind", "message", "email"?, "page"?, "website"?}. */
export async function submitFeedback(env: Env, body: Body) {
  // Quietly accept honeypot bot submissions without storing or emailing.
  if (typeof body.website === "string" && body.website.trim().length > 0) {
    return ok();
  }

  const kind = body.kind === undefined ? "feedback" : oneOf(body.kind, KINDS, "kind");
  if (typeof body.message !== "string") throw new HttpError(400, "message is required");
  const message = body.message.replace(/\r\n?/g, "\n").trim();
  if (message.length < MIN_MESSAGE) throw new HttpError(400, "message is too short");
  if (message.length > MAX_MESSAGE) throw new HttpError(400, "message is too long");

  let replyEmail: string | null = null;
  if (typeof body.email === "string" && body.email.trim().length > 0) {
    const trimmed = body.email.trim();
    if (trimmed.length > 254 || !EMAIL_RE.test(trimmed)) throw new HttpError(400, "invalid email");
    replyEmail = trimmed;
  }

  let page: string | null = null;
  if (typeof body.page === "string" && body.page.startsWith("/")) {
    page = body.page.slice(0, 80).replace(/[\u0000-\u001f\u007f]/g, "");
  }

  const now = Date.now();
  const recent = await env.DB.prepare("SELECT COUNT(*) AS count FROM feedback WHERE created_at > ?")
    .bind(now - DAY)
    .first<{ count: number }>();
  if ((recent?.count ?? 0) >= DAILY_LIMIT) {
    throw new HttpError(429, "too many messages today, please try again tomorrow");
  }

  await env.DB.prepare("INSERT INTO feedback (kind, message, reply_email, page, created_at) VALUES (?, ?, ?, ?, ?)")
    .bind(kind, message, replyEmail, page, now)
    .run();

  const lines = [
    `Type: ${KIND_LABELS[kind]}`,
    page ? `Page: ${page}` : null,
    replyEmail ? `Reply email: ${replyEmail}` : "Reply email: (anonymous)",
    "",
    message,
  ].filter((line): line is string => line !== null);

  await send(env, INBOX, {
    subject: `KeepTomorrow ${KIND_LABELS[kind]}`,
    text: lines.join("\n"),
  });

  return ok();
}
