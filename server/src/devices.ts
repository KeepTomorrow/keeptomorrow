import {
  lockRemovedEmail,
  offAlertsEmail,
  protectionOffEmail,
  send,
  unlockRequestedEmail,
  type Platform,
  type Recipient,
} from "./email";
import type { Env } from "./env";
import { DAY, HttpError, iso, json, ok, oneOf, randomToken, sha256, type Body } from "./http";
import { confirmedTrusted, endTrusted } from "./trusted";

export interface Device {
  id: string;
  platform: Platform;
  mode: "trusted" | "waiting";
  unlock_ready_at: number | null;
  unlock_emails: number;
  unlock_emails_day: number | null;
}

const MODES = ["trusted", "waiting"] as const;
const UNLOCK_EMAILS_PER_DAY = 3;
const OFF_ALERT_MINUTES = 6 * 60; // Shorter breaks are usually innocent: another VPN app, a battery saver.

/** POST /api/devices: {"platform", "mode"}. The device gets a random id and secret; only the secret's hash is kept. */
export async function register(env: Env, body: Body) {
  const platform = oneOf(body.platform, ["android", "windows", "ios", "macos"], "platform");
  const mode = oneOf(body.mode, MODES, "mode");
  const id = crypto.randomUUID();
  const secret = randomToken();
  await env.DB.prepare("INSERT INTO devices (id, secret_hash, platform, mode, last_check_in) VALUES (?, ?, ?, ?, ?)")
    .bind(id, await sha256(secret), platform, mode, Date.now())
    .run();
  return json({ id, secret }, 201);
}

/** The device in the path, if the request carries its secret as a bearer token. */
export async function authenticate(request: Request, env: Env, id: string): Promise<Device> {
  const secret = request.headers.get("Authorization")?.match(/^Bearer ([0-9a-f]{64})$/)?.[1];
  const device =
    secret &&
    (await env.DB.prepare("SELECT * FROM devices WHERE id = ? AND secret_hash = ?")
      .bind(id, await sha256(secret))
      .first<Device>());
  if (!device) throw new HttpError(401, "unauthorized");
  return device;
}

/** GET /api/devices/:id */
export async function status(env: Env, device: Device) {
  const trusted = await env.DB.prepare(
    "SELECT email, name, confirmed_at FROM trusted_people WHERE device_id = ? AND active = 1",
  )
    .bind(device.id)
    .first<{ email: string; name: string | null; confirmed_at: number | null }>();
  return json({
    platform: device.platform,
    mode: device.mode,
    unlock_ready_at: iso(device.unlock_ready_at),
    trusted: trusted && { email: trusted.email, name: trusted.name, confirmed: trusted.confirmed_at !== null },
  });
}

/** PATCH /api/devices/:id: {"mode"}, after the user changed who can unlock. */
export async function setMode(env: Env, device: Device, body: Body) {
  const mode = oneOf(body.mode, MODES, "mode");
  const cleanup = mode === "waiting" ? endTrusted(env, device.id) : []; // a waiting-period lock has no trusted person
  await env.DB.batch([env.DB.prepare("UPDATE devices SET mode = ? WHERE id = ?").bind(mode, device.id), ...cleanup]);
  return ok();
}

/** DELETE /api/devices/:id: the lock was removed. Tells a confirmed trusted person, then deletes everything about the device. */
export async function remove(env: Env, device: Device) {
  const trusted = await confirmedTrusted(env, device.id);
  if (trusted && !(await send(env, trusted.email, lockRemovedEmail(trusted, device.platform)))) {
    throw new HttpError(502, "email not sent");
  }
  await env.DB.batch([...endTrusted(env, device.id), env.DB.prepare("DELETE FROM devices WHERE id = ?").bind(device.id)]);
  return ok();
}

/**
 * POST /api/devices/:id/check-in, daily: {"off_minutes"?}, how long protection was off since the last one
 * (Android only). A check-in re-arms the "check-ins stopped" email.
 */
export async function checkIn(env: Env, device: Device, body: Body) {
  const minutes = body.off_minutes;
  if (minutes !== undefined && (typeof minutes !== "number" || !Number.isInteger(minutes) || minutes < 0)) {
    throw new HttpError(400, "off_minutes must be a whole number from 0");
  }
  await env.DB.prepare("UPDATE devices SET last_check_in = ?, alerted = 0 WHERE id = ?").bind(Date.now(), device.id).run();
  if (minutes === undefined) return ok();

  const trusted = await env.DB.prepare(
    `SELECT email, name, token, locale, off_alerts, asked_off_alerts FROM trusted_people
     WHERE device_id = ? AND active = 1 AND confirmed_at IS NOT NULL`,
  )
    .bind(device.id)
    .first<Recipient & { off_alerts: number; asked_off_alerts: number }>();
  if (!trusted) return ok();
  if (trusted.off_alerts) {
    // The device reports the same time again until this goes through.
    if (minutes >= OFF_ALERT_MINUTES && !(await send(env, trusted.email, protectionOffEmail(env, trusted, device.platform, minutes)))) {
      throw new HttpError(502, "email not sent");
    }
  } else if (!trusted.asked_off_alerts && (await send(env, trusted.email, offAlertsEmail(env, trusted, device.platform)))) {
    await env.DB.prepare("UPDATE trusted_people SET asked_off_alerts = 1 WHERE token = ?").bind(trusted.token).run();
  }
  return ok();
}

/** POST /api/devices/:id/events: {"type": "unlock_requested", "days"} or {"type": "unlock_cancelled"}. */
export async function event(env: Env, device: Device, body: Body) {
  const type = oneOf(body.type, ["unlock_requested", "unlock_cancelled"], "type");
  if (type === "unlock_cancelled") {
    await env.DB.prepare("UPDATE devices SET unlock_ready_at = NULL WHERE id = ?").bind(device.id).run();
    return ok();
  }
  const days = body.days; // 0 when the event comes late and the wait is already over
  if (typeof days !== "number" || !Number.isInteger(days) || days < 0 || days > 60) {
    throw new HttpError(400, "days must be a whole number from 0 to 60");
  }
  const now = Date.now();
  const readyAt = now + days * DAY;
  // One email per request: a request stays pending until unlock_cancelled, even once its wait is over,
  // so repeating it can't flood the trusted person. Devices drop a request 2 days after it's ready, so an
  // older one was cancelled without telling us, and a new request replaces it.
  const claimed = await env.DB.prepare(
    "UPDATE devices SET unlock_ready_at = ? WHERE id = ? AND (unlock_ready_at IS NULL OR unlock_ready_at <= ?)",
  ).bind(readyAt, device.id, now - 2 * DAY).run();
  if (!claimed.meta.changes) return ok();
  // Cancelling lets the next request email again, so a few a day at most. Later requests are only recorded.
  const today = Math.floor(now / DAY);
  const emailed = device.unlock_emails_day === today ? device.unlock_emails : 0;
  if (emailed >= UNLOCK_EMAILS_PER_DAY) return ok();
  const trusted = await confirmedTrusted(env, device.id);
  if (!trusted) return ok();
  if (!(await send(env, trusted.email, unlockRequestedEmail(env, trusted, device.platform, days, readyAt)))) {
    await env.DB.prepare("UPDATE devices SET unlock_ready_at = NULL WHERE id = ? AND unlock_ready_at = ?").bind(device.id, readyAt).run();
    throw new HttpError(502, "email not sent");
  }
  await env.DB.prepare("UPDATE devices SET unlock_emails = ?, unlock_emails_day = ? WHERE id = ?").bind(emailed + 1, today, device.id).run();
  return ok();
}
