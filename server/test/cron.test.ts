import { createScheduledController } from "cloudflare:test";
import { env } from "cloudflare:workers";
import { describe, expect, it } from "vitest";
import worker from "../src/index";
import { call, DAY, HOUR, mail, newDevice, SITE, sql, withTrusted } from "./helpers";

const runCron = () => worker.scheduled(createScheduledController(), env);
const silentFor = (ms: number) => sql("UPDATE devices SET last_check_in = ?", Date.now() - ms).run();

describe("cron", () => {
  it("emails once when a device stops checking in, and again only after check-ins resumed", async () => {
    const device = await withTrusted();
    mail.sent = [];
    await silentFor(47 * HOUR);
    await runCron();
    expect(mail.sent).toHaveLength(0);

    await silentFor(49 * HOUR);
    await runCron();
    await runCron();
    expect(mail.sent).toHaveLength(1);
    expect(mail.sent[0]).toMatchObject({ to: ["sam@example.com"], subject: "Check-ins stopped" });
    expect(mail.sent[0].text).toContain("Alex's phone hasn't checked in");
    expect(mail.sent[0].text).toContain(`${SITE}/stop?token=${device.token}`);

    await call("POST", `/api/devices/${device.id}/check-in`, undefined, device.secret);
    await runCron();
    expect(mail.sent).toHaveLength(1);
    await silentFor(49 * HOUR);
    await runCron();
    expect(mail.sent).toHaveLength(2);
  });

  it("tries again in the next run if the email failed", async () => {
    await withTrusted();
    await silentFor(49 * HOUR);
    mail.failing = true;
    await runCron();
    mail.failing = false;
    mail.sent = [];
    await runCron();
    expect(mail.sent).toHaveLength(1);
  });

  it("emails nobody without a confirmed trusted person", async () => {
    await newDevice("android", "waiting");
    const unconfirmed = await newDevice();
    await call("PUT", `/api/devices/${unconfirmed.id}/trusted`, { email: "sam@example.com" }, unconfirmed.secret);
    mail.sent = [];
    await silentFor(10 * DAY);
    await runCron();
    expect(mail.sent).toHaveLength(0);
  });

  it("emails at most 40 a run and marks them all", async () => {
    for (let i = 0; i < 41; i++) {
      await sql("INSERT INTO devices (id, secret_hash, platform, mode, last_check_in) VALUES (?, '', 'android', 'trusted', ?)", `d${i}`, Date.now() - 3 * DAY).run();
      await sql(
        "INSERT INTO trusted_people (device_id, email, mailbox, token, created_at, confirmed_at) VALUES (?1, ?2, ?2, ?1, 0, 0)",
        `d${i}`,
        `p${i}@example.com`,
      ).run();
    }
    await runCron();
    expect(mail.sent).toHaveLength(40);
    expect(await sql("SELECT count(*) AS n FROM devices WHERE alerted = 1").first("n")).toBe(40);
    await runCron();
    await runCron();
    expect(mail.sent).toHaveLength(41);
  });

  it("deletes a device silent for 90 days, like a removed lock", async () => {
    const device = await withTrusted();
    const unconfirmed = await newDevice();
    await call("PUT", `/api/devices/${unconfirmed.id}/trusted`, { email: "kim@example.com", name: "Jo" }, unconfirmed.secret);
    await silentFor(89 * DAY);
    await runCron();
    expect(await sql("SELECT count(*) AS n FROM devices").first("n")).toBe(2);

    await silentFor(90 * DAY + HOUR);
    await runCron();
    expect(await sql("SELECT count(*) AS n FROM devices").first("n")).toBe(0);
    // The unconfirmed address stays, without the name, until the 7-day cleanup.
    expect((await sql("SELECT email, device_id, name, active FROM trusted_people").all()).results).toEqual([
      { email: "kim@example.com", device_id: null, name: null, active: 0 },
    ]);
    expect((await call("POST", `/api/devices/${device.id}/check-in`, undefined, device.secret)).status).toBe(401);
  });

  it("deletes unconfirmed addresses after 7 days and keeps confirmed ones", async () => {
    await withTrusted();
    const device = await newDevice();
    await call("PUT", `/api/devices/${device.id}/trusted`, { email: "kim@example.com" }, device.secret);
    await sql("UPDATE trusted_people SET created_at = ?", Date.now() - 6 * DAY).run();
    await runCron();
    expect(await sql("SELECT count(*) AS n FROM trusted_people").first("n")).toBe(2);

    await sql("UPDATE trusted_people SET created_at = ?", Date.now() - 7 * DAY - HOUR).run();
    await runCron();
    const emails = (await sql("SELECT email FROM trusted_people").all()).results.map((r) => r.email);
    expect(emails).toEqual(["sam@example.com"]);
  });

  it("forgets earlier days' count of confirm emails", async () => {
    const today = Math.floor(Date.now() / DAY);
    await sql("INSERT INTO confirm_emails (day, count) VALUES (?, 3), (?, 2)", today - 1, today).run();
    await runCron();
    expect((await sql("SELECT day FROM confirm_emails").all()).results).toEqual([{ day: today }]);
  });
});
