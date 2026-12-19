import type { Device } from "./devices";
import { confirmEmail, send, unlockRequestedEmail, type Recipient } from "./email";
import type { Env } from "./env";
import { DAY, HttpError, ok, randomToken, type Body } from "./http";

// Confirm emails, so the endpoint can't be used to spam someone: per device and per mailbox in 24 hours,
// and in all per day, which keeps most of the email quota (100 a day on Resend's free plan) for the alerts.
const PER_DEVICE = 5;
const PER_ADDRESS = 3;
const PER_DAY = 50;

const EMAIL = /^[^\s@<>()[\],;:"]+@[a-z0-9-]+(\.[a-z0-9-]+)+$/;
const NAME = /^[\p{L}\p{M}'’ -]{1,40}$/u;
const TOKEN = /^[0-9a-f]{64}$/;

/** What the trusted person agrees to on the /confirm page, stored with their confirmation. */
export const CONSENT =
  "I agree that KeepTomorrow keeps my email address and sends me emails about this lock: when they ask " +
  "for an unlock without my PIN, when the lock is removed, when their device stops checking in for about " +
  "48 hours, and when its protection was off for more than about 6 hours. I can stop them at any time.";

/** The mailbox an address reaches: without a +tag, and for Gmail without dots. */
export function mailbox(email: string) {
  const [local, domain] = email.split("@");
  const name = local.split("+")[0];
  return domain === "gmail.com" || domain === "googlemail.com" ? `${name.replaceAll(".", "")}@gmail.com` : `${name}@${domain}`;
}

/**
 * PUT /api/devices/:id/trusted: {"email", "name"?}. Replaces the trusted person and emails them a confirm link,
 * or only changes the name if this address already confirmed.
 */
export async function setTrusted(env: Env, device: Device, body: Body) {
  if (device.mode !== "trusted") throw new HttpError(409, "this lock has no trusted person");
  const email = typeof body.email === "string" ? body.email.trim().toLowerCase() : "";
  if (email.length > 254 || !EMAIL.test(email)) throw new HttpError(400, "invalid email");
  const name = body.name == null ? null : String(body.name).trim() || null;
  if (name !== null && !NAME.test(name)) throw new HttpError(400, "invalid name");

  const current = await env.DB.prepare("SELECT email, confirmed_at FROM trusted_people WHERE device_id = ? AND active = 1")
    .bind(device.id)
    .first<{ email: string; confirmed_at: number | null }>();
  if (current?.email === email && current.confirmed_at !== null) {
    // Asking again never undoes a confirmation.
    await env.DB.prepare("UPDATE trusted_people SET name = ? WHERE device_id = ? AND active = 1").bind(name, device.id).run();
    return ok();
  }
  // Someone new: the old person gets no more emails, even if this confirm email can't go out.
  if (current && current.email !== email) await env.DB.batch(endTrusted(env, device.id));

  const box = mailbox(email);
  const now = Date.now();
  const today = Math.floor(now / DAY);
  const sent = await env.DB.prepare(
    `SELECT total(device_id = ?1) AS device, total(mailbox = ?2) AS address,
       coalesce((SELECT count FROM confirm_emails WHERE day = ?4), 0) AS today
     FROM trusted_people WHERE created_at > ?3 AND (device_id = ?1 OR mailbox = ?2)`,
  )
    .bind(device.id, box, now - DAY, today)
    .first<{ device: number; address: number; today: number }>();
  if (sent!.device >= PER_DEVICE || sent!.address >= PER_ADDRESS || sent!.today >= PER_DAY) {
    throw new HttpError(429, "too many confirm emails, try again tomorrow");
  }

  const token = randomToken();
  if (!(await send(env, email, confirmEmail(env, token, device.platform)))) throw new HttpError(502, "email not sent");
  await env.DB.batch([
    ...endTrusted(env, device.id),
    env.DB.prepare(
      "INSERT INTO trusted_people (device_id, email, mailbox, name, token, created_at) VALUES (?, ?, ?, ?, ?, ?)",
    ).bind(device.id, email, box, name, token, now),
    env.DB.prepare("INSERT INTO confirm_emails (day, count) VALUES (?, 1) ON CONFLICT (day) DO UPDATE SET count = count + 1")
      .bind(today),
  ]);
  return ok();
}

/**
 * Ends the trusted person of the devices whose ids `devices` (SQL) selects. A confirmed one is deleted;
 * unconfirmed rows stay, inactive and without the name, until the 7-day cleanup, so the limits above hold.
 */
export const endTrustedOf = (env: Env, devices: string, ...params: unknown[]) => [
  env.DB.prepare(`DELETE FROM trusted_people WHERE confirmed_at IS NOT NULL AND device_id IN (${devices})`).bind(...params),
  env.DB.prepare(`UPDATE trusted_people SET active = 0, name = NULL WHERE device_id IN (${devices})`).bind(...params),
];

export const endTrusted = (env: Env, deviceId: string) => endTrustedOf(env, "?", deviceId);

/** The device's trusted person, if they confirmed. Only they get emails about the lock. */
export const confirmedTrusted = (env: Env, deviceId: string) =>
  env.DB.prepare(
    "SELECT email, name, token FROM trusted_people WHERE device_id = ? AND active = 1 AND confirmed_at IS NOT NULL",
  )
    .bind(deviceId)
    .first<Recipient>();

function linkToken(body: Body) {
  if (typeof body.token !== "string" || !TOKEN.test(body.token)) throw new HttpError(400, "invalid token");
  return body.token;
}

/** POST /api/trusted/confirm: {"token"}, sent by the /confirm page after the person ticks their consent. */
export async function confirm(env: Env, body: Body) {
  const link = linkToken(body);
  const person = await env.DB.prepare(
    `SELECT t.email, t.name, t.token, t.confirmed_at, t.off_alerts, d.platform, d.unlock_ready_at
     FROM trusted_people t JOIN devices d ON d.id = t.device_id WHERE t.token = ? AND t.active = 1`,
  )
    .bind(link)
    .first<Recipient & Pick<Device, "platform" | "unlock_ready_at"> & { confirmed_at: number | null; off_alerts: number }>();
  if (!person) throw new HttpError(404, "link not valid");
  if (person.confirmed_at !== null) {
    // Confirmed before "protection was off" emails existed: agreeing to the new words adds them.
    if (!person.off_alerts) {
      await env.DB.prepare("UPDATE trusted_people SET consent = ?, off_alerts = 1 WHERE token = ?").bind(CONSENT, link).run();
    }
    return ok();
  }

  const now = Date.now();
  const first = await env.DB.prepare(
    "UPDATE trusted_people SET confirmed_at = ?, consent = ?, off_alerts = 1 WHERE token = ? AND active = 1 AND confirmed_at IS NULL",
  )
    .bind(now, CONSENT, link)
    .run();
  // An unlock requested before they confirmed was emailed to no one, so they hear about it now.
  const readyAt = person.unlock_ready_at;
  if (first.meta.changes && readyAt !== null) {
    const days = Math.max(0, Math.ceil((readyAt - now) / DAY));
    if (!(await send(env, person.email, unlockRequestedEmail(env, person, person.platform, days, readyAt)))) {
      await env.DB.prepare("UPDATE trusted_people SET confirmed_at = NULL, consent = NULL, off_alerts = 0 WHERE token = ?")
        .bind(link)
        .run();
      throw new HttpError(502, "email not sent");
    }
  }
  return ok();
}

/** POST /api/trusted/stop: {"token"}, sent by the /stop page. Deletes the address, so no more emails. */
export async function stop(env: Env, body: Body) {
  const result = await env.DB.prepare("DELETE FROM trusted_people WHERE token = ?").bind(linkToken(body)).run();
  if (!result.meta.changes) throw new HttpError(404, "link not valid");
  return ok();
}
