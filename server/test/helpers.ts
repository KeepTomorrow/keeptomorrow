import { env, exports } from "cloudflare:workers";
import { expect } from "vitest";

export const SITE = "https://keeptomorrow.app";
export const HOUR = 60 * 60 * 1000;
export const DAY = 24 * HOUR;

/** What the mocked Resend API received. Set `failing` to make it refuse. */
export const mail = {
  sent: [] as { from: string; to: string[]; subject: string; text: string }[],
  failing: false,
};

export const request = (path: string, init?: RequestInit) => exports.default.fetch(SITE + path, init);

/** Calls the JSON API, with a device secret as the bearer token if given. */
export async function call(method: string, path: string, body?: unknown, secret?: string) {
  const response = await request(path, {
    method,
    headers: secret ? { Authorization: `Bearer ${secret}` } : {},
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  return { status: response.status, body: (await response.json()) as Record<string, any> };
}

export async function newDevice(platform = "android", mode = "trusted") {
  const { status, body } = await call("POST", "/api/devices", { platform, mode });
  expect(status).toBe(201);
  return body as { id: string; secret: string };
}

/** The token in the link of the last email sent. */
export const lastToken = () => mail.sent.at(-1)!.text.match(/token=([0-9a-f]{64})/)![1];

/** A device whose trusted person confirmed. */
export async function withTrusted(platform = "android", name: string | null = "Alex") {
  const device = await newDevice(platform);
  await call("PUT", `/api/devices/${device.id}/trusted`, { email: "sam@example.com", name }, device.secret);
  const token = lastToken();
  expect((await call("POST", "/api/trusted/confirm", { token })).status).toBe(200);
  return { ...device, token };
}

export const sql = (query: string, ...params: unknown[]) => env.DB.prepare(query).bind(...params);
