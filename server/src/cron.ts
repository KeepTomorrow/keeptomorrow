import type { Device } from "./devices";
import { checkInsStoppedEmail, send, type Recipient } from "./email";
import type { Env } from "./env";
import { DAY } from "./http";
import { endTrustedOf } from "./trusted";

const SILENT = 2 * DAY;
const GONE = 90 * DAY;
const UNCONFIRMED = 7 * DAY;

/** Hourly: deletes what's no longer needed, then tells trusted people when a device stopped checking in. */
export async function cron(env: Env) {
  const now = Date.now();
  // A device silent for 90 days was reset, replaced or uninstalled, so it's deleted like a removed lock.
  await env.DB.batch([
    ...endTrustedOf(env, "SELECT id FROM devices WHERE last_check_in < ?", now - GONE),
    env.DB.prepare("DELETE FROM devices WHERE last_check_in < ?").bind(now - GONE),
    env.DB.prepare("DELETE FROM trusted_people WHERE confirmed_at IS NULL AND created_at < ?").bind(now - UNCONFIRMED),
    env.DB.prepare("DELETE FROM confirm_emails WHERE day < ?").bind(Math.floor(now / DAY)),
  ]);

  // Once per silence: `alerted` stays set until the device checks in again. Emails and database calls
  // count toward the free plan's 50 subrequests a run, so at most 40 emails; the rest go out in the next runs.
  const { results } = await env.DB.prepare(
    `SELECT d.id, d.platform, t.email, t.name, t.token, t.locale FROM devices d
     JOIN trusted_people t ON t.device_id = d.id AND t.active = 1 AND t.confirmed_at IS NOT NULL
     WHERE d.alerted = 0 AND d.last_check_in < ? LIMIT 40`,
  )
    .bind(now - SILENT)
    .all<Recipient & Pick<Device, "id" | "platform">>();
  const alerted: string[] = [];
  for (const device of results) {
    if (await send(env, device.email, checkInsStoppedEmail(env, device, device.platform))) alerted.push(device.id);
  }
  if (alerted.length) {
    await env.DB.prepare("UPDATE devices SET alerted = 1 WHERE id IN (SELECT value FROM json_each(?))")
      .bind(JSON.stringify(alerted))
      .run();
  }
}
