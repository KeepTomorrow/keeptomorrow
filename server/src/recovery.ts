// Windows waiting-period locks back up their recovery code (the password of the app's admin account)
// here, in case the app breaks. It's encrypted at rest and only released after a 7-day wait.
import type { Device } from "./devices";
import type { Env } from "./env";
import { DAY, HttpError, hex, iso, json, ok, type Body } from "./http";

const WAIT = 7 * DAY;

export const releaseReadyAt = (device: Device) =>
  device.recovery_requested_at === null ? null : device.recovery_requested_at + WAIT;

const utf8 = (text: string) => new TextEncoder().encode(text);
const unhex = (text: string) => new Uint8Array(text.match(/../g)!.map((pair) => parseInt(pair, 16)));

async function key(env: Env) {
  if (!/^[0-9a-f]{64}$/i.test(env.RECOVERY_KEY)) throw new Error("RECOVERY_KEY must be 64 hex characters");
  return crypto.subtle.importKey("raw", unhex(env.RECOVERY_KEY), "AES-GCM", false, ["encrypt", "decrypt"]);
}

// The device id is bound in as additional data, so a stored code only decrypts for its own device.
async function encrypt(env: Env, deviceId: string, code: string) {
  const iv = crypto.getRandomValues(new Uint8Array(12));
  const sealed = await crypto.subtle.encrypt({ name: "AES-GCM", iv, additionalData: utf8(deviceId) }, await key(env), utf8(code));
  return hex(iv) + hex(sealed);
}

async function decrypt(env: Env, deviceId: string, stored: string) {
  const bytes = unhex(stored);
  const plain = await crypto.subtle.decrypt(
    { name: "AES-GCM", iv: bytes.slice(0, 12), additionalData: utf8(deviceId) },
    await key(env),
    bytes.slice(12),
  );
  return new TextDecoder().decode(plain);
}

function storedCode(device: Device) {
  if (device.recovery_code === null) throw new HttpError(404, "no recovery code");
  return device.recovery_code;
}

/** PUT /api/devices/:id/recovery: {"code"}. Replacing the code also cancels a requested release. */
export async function storeCode(env: Env, device: Device, body: Body) {
  if (device.platform !== "windows" || device.mode !== "waiting") {
    throw new HttpError(409, "only for Windows waiting-period locks");
  }
  if (typeof body.code !== "string" || !body.code || body.code.length > 256) throw new HttpError(400, "invalid code");
  await env.DB.prepare("UPDATE devices SET recovery_code = ?, recovery_requested_at = NULL WHERE id = ?")
    .bind(await encrypt(env, device.id, body.code), device.id)
    .run();
  return ok();
}

/** POST /api/devices/:id/recovery/release: starts the 7-day wait, or keeps the one already running. */
export async function requestRelease(env: Env, device: Device) {
  storedCode(device);
  const requestedAt = device.recovery_requested_at ?? Date.now();
  await env.DB.prepare("UPDATE devices SET recovery_requested_at = ? WHERE id = ?").bind(requestedAt, device.id).run();
  return json({ ready_at: iso(requestedAt + WAIT) });
}

/** DELETE /api/devices/:id/recovery/release */
export async function cancelRelease(env: Env, device: Device) {
  await env.DB.prepare("UPDATE devices SET recovery_requested_at = NULL WHERE id = ?").bind(device.id).run();
  return ok();
}

/** GET /api/devices/:id/recovery: the code, once the wait is over. */
export async function fetchCode(env: Env, device: Device) {
  const code = storedCode(device);
  const readyAt = releaseReadyAt(device);
  if (readyAt === null) throw new HttpError(403, "release not requested");
  if (Date.now() < readyAt) throw new HttpError(403, "still waiting", { ready_at: iso(readyAt) });
  return json({ code: await decrypt(env, device.id, code) });
}
