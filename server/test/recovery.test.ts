import { env } from "cloudflare:workers";
import { describe, expect, it } from "vitest";
import { hex } from "../src/http";
import worker from "../src/index";
import { call, DAY, newDevice, SITE, sql } from "./helpers";

const CODE = "Kq7-Tz2-Mw9-Rb4";

async function windowsWithCode() {
  const device = await newDevice("windows", "waiting");
  expect((await call("PUT", `/api/devices/${device.id}/recovery`, { code: CODE }, device.secret)).status).toBe(200);
  return device;
}

const recovery = (device: { id: string; secret: string }, method: string, rest = "") =>
  call(method, `/api/devices/${device.id}/recovery${rest}`, undefined, device.secret);

describe("recovery code", () => {
  it("is only kept for Windows waiting-period locks", async () => {
    for (const [platform, mode] of [["android", "waiting"], ["windows", "trusted"]]) {
      const device = await newDevice(platform, mode);
      const { status } = await call("PUT", `/api/devices/${device.id}/recovery`, { code: CODE }, device.secret);
      expect(status).toBe(409);
    }
    const device = await newDevice("windows", "waiting");
    for (const code of ["", 42, "x".repeat(257)]) {
      expect((await call("PUT", `/api/devices/${device.id}/recovery`, { code }, device.secret)).status).toBe(400);
    }
  });

  it("is stored encrypted", async () => {
    const device = await windowsWithCode();
    const stored = (await sql("SELECT recovery_code FROM devices").first("recovery_code")) as string;
    expect(stored).toMatch(/^[0-9a-f]+$/);
    expect(stored).not.toContain(CODE);
    expect(stored).not.toContain(hex(new TextEncoder().encode(CODE)));
    expect((await call("GET", `/api/devices/${device.id}`, undefined, device.secret)).body.recovery).toEqual({
      release_ready_at: null,
    });
  });

  it("is released only 7 days after a request", async () => {
    const device = await windowsWithCode();
    expect((await recovery(device, "GET")).body).toEqual({ error: "release not requested" });

    const { status, body } = await recovery(device, "POST", "/release");
    expect(status).toBe(200);
    expect(Date.parse(body.ready_at) - Date.now()).toBeGreaterThan(7 * DAY - 60_000);
    expect((await recovery(device, "POST", "/release")).body.ready_at).toBe(body.ready_at); // the wait doesn't restart
    expect(await recovery(device, "GET")).toEqual({ status: 403, body: { error: "still waiting", ready_at: body.ready_at } });

    await sql("UPDATE devices SET recovery_requested_at = recovery_requested_at - ?", 7 * DAY - 60_000).run();
    expect((await recovery(device, "GET")).status).toBe(403);
    await sql("UPDATE devices SET recovery_requested_at = recovery_requested_at - ?", 60_000).run();
    expect(await recovery(device, "GET")).toEqual({ status: 200, body: { code: CODE } });
  });

  it("can be cancelled", async () => {
    const device = await windowsWithCode();
    await recovery(device, "POST", "/release");
    expect((await recovery(device, "DELETE", "/release")).status).toBe(200);
    await sql("UPDATE devices SET recovery_requested_at = recovery_requested_at - ?", 8 * DAY).run();
    expect((await recovery(device, "GET")).body).toEqual({ error: "release not requested" });
  });

  it("only decrypts for its own device", async () => {
    await windowsWithCode();
    const other = await windowsWithCode();
    await sql("UPDATE devices SET recovery_code = (SELECT recovery_code FROM devices WHERE id != ?1) WHERE id = ?1", other.id).run();
    await sql("UPDATE devices SET recovery_requested_at = 0").run();
    expect((await recovery(other, "GET")).status).toBe(500);
  });

  it("refuses to use a key that isn't 64 hex characters", async () => {
    const device = await newDevice("windows", "waiting");
    for (const RECOVERY_KEY of ["", "0123456789abcdef".repeat(3), "zz".repeat(32), btoa("k".repeat(48))]) {
      const response = await worker.fetch(
        new Request(`${SITE}/api/devices/${device.id}/recovery`, {
          method: "PUT",
          headers: { Authorization: `Bearer ${device.secret}` },
          body: JSON.stringify({ code: CODE }),
        }),
        { ...env, RECOVERY_KEY },
      );
      expect(response.status, RECOVERY_KEY).toBe(500);
    }
    expect(await sql("SELECT recovery_code FROM devices").first("recovery_code")).toBeNull();
  });

  it("answers 404 when there's no code", async () => {
    const device = await newDevice("windows", "waiting");
    expect((await recovery(device, "POST", "/release")).status).toBe(404);
    expect((await recovery(device, "GET")).body).toEqual({ error: "no recovery code" });
  });

  it("is deleted when the lock switches to a trusted person, or is removed", async () => {
    const device = await windowsWithCode();
    await call("PATCH", `/api/devices/${device.id}`, { mode: "trusted" }, device.secret);
    expect(await sql("SELECT recovery_code FROM devices").first("recovery_code")).toBeNull();

    const removed = await windowsWithCode();
    await call("DELETE", `/api/devices/${removed.id}`, undefined, removed.secret);
    expect(await sql("SELECT count(*) AS n FROM devices WHERE id = ?", removed.id).first("n")).toBe(0);
  });
});
