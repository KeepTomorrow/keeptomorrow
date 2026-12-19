import { describe, expect, it } from "vitest";
import { call, DAY, mail, newDevice, request, SITE, sql, withTrusted } from "./helpers";

const ROUTES = [
  ["GET", ""],
  ["PATCH", ""],
  ["DELETE", ""],
  ["POST", "/check-in"],
  ["POST", "/events"],
  ["PUT", "/trusted"],
];

describe("devices", () => {
  it("registers with a random id and secret, keeping only the secret's hash", async () => {
    const device = await newDevice("windows", "waiting");
    expect(device.id).toMatch(/^[0-9a-f-]{36}$/);
    expect(device.secret).toMatch(/^[0-9a-f]{64}$/);
    const row = await sql("SELECT * FROM devices WHERE id = ?", device.id).first();
    expect(row).toMatchObject({ platform: "windows", mode: "waiting", alerted: 0, unlock_ready_at: null });
    expect(JSON.stringify(row)).not.toContain(device.secret);
  });

  it("rejects a bad registration", async () => {
    expect((await call("POST", "/api/devices", { platform: "linux", mode: "trusted" })).status).toBe(400);
    expect((await call("POST", "/api/devices", { platform: "android" })).status).toBe(400);
    expect((await call("POST", "/api/devices", "android")).status).toBe(400);
    expect(await sql("SELECT count(*) AS n FROM devices").first("n")).toBe(0);
  });

  it("refuses every device call without the device's own secret", async () => {
    const device = await newDevice();
    const other = await newDevice();
    for (const [method, rest] of ROUTES) {
      for (const secret of [undefined, other.secret, "0".repeat(64), "not-hex"]) {
        const { status, body } = await call(method, `/api/devices/${device.id}${rest}`, method === "GET" ? undefined : {}, secret);
        expect(status, `${method} ${rest}`).toBe(401);
        expect(body).toEqual({ error: "unauthorized" });
      }
    }
    expect((await call("GET", "/api/devices/someone-else", undefined, device.secret)).status).toBe(401);
    const plain = await request(`/api/devices/${device.id}`, { headers: { Authorization: device.secret } });
    expect(plain.status).toBe(401);
  });

  it("answers 404 for unknown API paths", async () => {
    const device = await newDevice();
    expect(await call("GET", "/api/nothing")).toEqual({ status: 404, body: { error: "not found" } });
    expect((await call("GET", "/api/report")).status).toBe(404);
    expect((await call("POST", `/api/devices/${device.id}/other`, {}, device.secret)).status).toBe(404);
  });

  it("shows its status", async () => {
    const device = await newDevice();
    expect((await call("GET", `/api/devices/${device.id}`, undefined, device.secret)).body).toEqual({
      platform: "android",
      mode: "trusted",
      unlock_ready_at: null,
      trusted: null,
    });
  });

  it("checks in", async () => {
    const device = await newDevice();
    await sql("UPDATE devices SET last_check_in = 0, alerted = 1").run();
    expect(await call("POST", `/api/devices/${device.id}/check-in`, undefined, device.secret)).toEqual({
      status: 200,
      body: { ok: true },
    });
    const row = await sql("SELECT last_check_in, alerted FROM devices").first<{ last_check_in: number; alerted: number }>();
    expect(Date.now() - row!.last_check_in).toBeLessThan(60_000);
    expect(row!.alerted).toBe(0);
  });

  it("tells the confirmed trusted person about an unlock request", async () => {
    const device = await withTrusted();
    mail.sent = [];
    const { status } = await call("POST", `/api/devices/${device.id}/events`, { type: "unlock_requested", days: 30 }, device.secret);
    expect(status).toBe(200);
    const readyAt = (await call("GET", `/api/devices/${device.id}`, undefined, device.secret)).body.unlock_ready_at;
    expect(Date.parse(readyAt) - Date.now()).toBeGreaterThan(30 * DAY - 60_000);

    expect(mail.sent).toHaveLength(1);
    expect(mail.sent[0]).toMatchObject({ to: ["sam@example.com"], subject: "An unlock was requested" });
    expect(mail.sent[0].text).toContain("Alex's phone");
    expect(mail.sent[0].text).toContain("30-day wait");
    expect(mail.sent[0].text).toContain(`${SITE}/stop?token=${device.token}`);
  });

  it("says an unlock is open now when the request arrives after the wait", async () => {
    const device = await withTrusted();
    mail.sent = [];
    expect((await call("POST", `/api/devices/${device.id}/events`, { type: "unlock_requested", days: 0 }, device.secret)).status).toBe(200);
    expect(mail.sent[0].text).toContain("Its waiting period is over, so it can be unlocked without your PIN now.");
  });

  it("emails nobody about an unlock without a confirmed trusted person", async () => {
    const device = await newDevice("android", "waiting");
    await call("POST", `/api/devices/${device.id}/events`, { type: "unlock_requested", days: 7 }, device.secret);
    const trusted = await newDevice();
    await call("PUT", `/api/devices/${trusted.id}/trusted`, { email: "sam@example.com" }, trusted.secret);
    await call("POST", `/api/devices/${trusted.id}/events`, { type: "unlock_requested", days: 30 }, trusted.secret);
    expect(mail.sent.map((m) => m.subject)).toEqual(["Someone asked you to be their trusted person"]);
  });

  it("cancels an unlock request", async () => {
    const device = await newDevice();
    await call("POST", `/api/devices/${device.id}/events`, { type: "unlock_requested", days: 7 }, device.secret);
    await call("POST", `/api/devices/${device.id}/events`, { type: "unlock_cancelled" }, device.secret);
    expect(await sql("SELECT unlock_ready_at FROM devices").first("unlock_ready_at")).toBeNull();
  });

  it("rejects bad events", async () => {
    const device = await newDevice();
    for (const body of [{}, { type: "lock_broken" }, ...[-1, 61, 1.5, "7", null].map((days) => ({ type: "unlock_requested", days }))]) {
      expect((await call("POST", `/api/devices/${device.id}/events`, body, device.secret)).status, JSON.stringify(body)).toBe(400);
    }
  });

  it("answers 502 when the unlock email fails, so the app can retry", async () => {
    const device = await withTrusted();
    mail.failing = true;
    const { status } = await call("POST", `/api/devices/${device.id}/events`, { type: "unlock_requested", days: 30 }, device.secret);
    expect(status).toBe(502);
    mail.failing = false;
    mail.sent = [];
    expect((await call("POST", `/api/devices/${device.id}/events`, { type: "unlock_requested", days: 30 }, device.secret)).status).toBe(200);
    expect(mail.sent).toHaveLength(1);
  });

  it("sends one email per unlock request, however often the app repeats it", async () => {
    const device = await withTrusted();
    mail.sent = [];
    const request = () => call("POST", `/api/devices/${device.id}/events`, { type: "unlock_requested", days: 30 }, device.secret);
    for (let i = 0; i < 3; i++) expect((await request()).status).toBe(200);
    expect(mail.sent).toHaveLength(1);
    await call("POST", `/api/devices/${device.id}/events`, { type: "unlock_cancelled" }, device.secret);
    await request();
    expect(mail.sent).toHaveLength(2);
  });

  it("emails at most 3 unlock requests a day, so asking and cancelling can't flood the trusted person", async () => {
    const device = await withTrusted();
    mail.sent = [];
    const event = (type: string) => call("POST", `/api/devices/${device.id}/events`, { type, days: 30 }, device.secret);
    for (let i = 0; i < 5; i++) {
      expect((await event("unlock_requested")).status).toBe(200);
      await event("unlock_cancelled");
    }
    await event("unlock_requested");
    expect(mail.sent).toHaveLength(3);
    expect(await sql("SELECT unlock_ready_at FROM devices").first("unlock_ready_at")).not.toBeNull(); // Still recorded.
    await event("unlock_cancelled");
    await sql("UPDATE devices SET unlock_emails_day = unlock_emails_day - 1").run(); // The next day.
    await event("unlock_requested");
    expect(mail.sent).toHaveLength(4);
  });

  it("keeps a request pending after its wait is over, so repeats send no email", async () => {
    const device = await withTrusted();
    mail.sent = [];
    const request = (days: number) => call("POST", `/api/devices/${device.id}/events`, { type: "unlock_requested", days }, device.secret);
    for (let i = 0; i < 3; i++) expect((await request(0)).status).toBe(200);
    expect(mail.sent).toHaveLength(1);
    const readyAt = await sql("SELECT unlock_ready_at FROM devices").first("unlock_ready_at");
    await request(30);
    expect(mail.sent).toHaveLength(1);
    expect(await sql("SELECT unlock_ready_at FROM devices").first("unlock_ready_at")).toBe(readyAt);
  });

  it("replaces a request the device has dropped, even if its cancel never arrived", async () => {
    const device = await withTrusted();
    const request = () => call("POST", `/api/devices/${device.id}/events`, { type: "unlock_requested", days: 30 }, device.secret);
    await request();
    mail.sent = [];
    await sql("UPDATE devices SET unlock_ready_at = ?", Date.now() - 2 * DAY + 60_000).run(); // Still open on the device.
    await request();
    expect(mail.sent).toHaveLength(0);
    await sql("UPDATE devices SET unlock_ready_at = ?", Date.now() - 2 * DAY).run(); // Dropped by the device.
    await request();
    expect(mail.sent).toHaveLength(1);
    expect(await sql("SELECT unlock_ready_at FROM devices").first("unlock_ready_at")).toBeGreaterThan(Date.now() + 29 * DAY);
  });

  it("ends the trusted person when it switches to a waiting period", async () => {
    const device = await withTrusted();
    expect((await call("PATCH", `/api/devices/${device.id}`, { mode: "waiting" }, device.secret)).status).toBe(200);
    expect((await call("PATCH", `/api/devices/${device.id}`, { mode: "other" }, device.secret)).status).toBe(400);
    const { body } = await call("GET", `/api/devices/${device.id}`, undefined, device.secret);
    expect(body).toMatchObject({ mode: "waiting", trusted: null });
    expect(await sql("SELECT count(*) AS n FROM trusted_people").first("n")).toBe(0);
  });

  it("removes the lock: tells the trusted person, then deletes everything", async () => {
    const device = await withTrusted("windows", null);
    mail.sent = [];
    expect((await call("DELETE", `/api/devices/${device.id}`, undefined, device.secret)).status).toBe(200);
    expect(mail.sent).toMatchObject([{ to: ["sam@example.com"], subject: "The lock was removed" }]);
    expect(mail.sent[0].text).toContain("the computer you're the trusted person for");
    expect(await sql("SELECT count(*) AS n FROM devices").first("n")).toBe(0);
    expect(await sql("SELECT count(*) AS n FROM trusted_people").first("n")).toBe(0);
    expect((await call("GET", `/api/devices/${device.id}`, undefined, device.secret)).status).toBe(401);
  });

  it("keeps the device when the removal email fails, so the app can retry", async () => {
    const device = await withTrusted();
    mail.failing = true;
    expect((await call("DELETE", `/api/devices/${device.id}`, undefined, device.secret)).status).toBe(502);
    expect(await sql("SELECT count(*) AS n FROM devices").first("n")).toBe(1);
  });

  describe("protection off", () => {
    const checkIn = (device: { id: string; secret: string }, off_minutes?: unknown) =>
      call("POST", `/api/devices/${device.id}/check-in`, off_minutes === undefined ? {} : { off_minutes }, device.secret);

    it("emails after about 6 hours off, not before", async () => {
      const device = await withTrusted();
      mail.sent = [];
      expect((await checkIn(device, 359)).status).toBe(200);
      expect(mail.sent).toHaveLength(0);
      expect((await checkIn(device, 400)).status).toBe(200);
      expect(mail.sent.map((m) => m.subject)).toEqual(["Protection was off"]);
      expect(mail.sent[0].text).toContain("Alex's phone was off for about 7 hours");
      expect(mail.sent[0].text).toContain(`/stop?token=${device.token}`);
    });

    it("fails the check-in when the email fails, so the app reports it again", async () => {
      const device = await withTrusted();
      mail.failing = true;
      expect((await checkIn(device, 400)).status).toBe(502);
    });

    it("refuses a bad number and stays quiet for apps that don't report it", async () => {
      const device = await withTrusted();
      mail.sent = [];
      expect((await checkIn(device, -1)).status).toBe(400);
      expect((await checkIn(device, 1.5)).status).toBe(400);
      expect((await checkIn(device)).status).toBe(200);
      expect(mail.sent).toHaveLength(0);
    });

    it("asks someone who confirmed before once, and emails them only after they agree", async () => {
      const device = await withTrusted();
      await sql("UPDATE trusted_people SET off_alerts = 0, consent = 'older words'").run();
      mail.sent = [];
      await checkIn(device, 400);
      await checkIn(device, 400);
      expect(mail.sent.map((m) => m.subject)).toEqual(["New: an email when protection is off"]);
      expect(mail.sent[0].text).toContain(`/confirm?token=${device.token}`);

      expect((await call("POST", "/api/trusted/confirm", { token: device.token })).status).toBe(200);
      const row = await sql("SELECT off_alerts, consent FROM trusted_people").first<{ off_alerts: number; consent: string }>();
      expect(row!.off_alerts).toBe(1);
      expect(row!.consent).toContain("protection was off");
      await checkIn(device, 400);
      expect(mail.sent.at(-1)!.subject).toBe("Protection was off");
    });
  });
});
