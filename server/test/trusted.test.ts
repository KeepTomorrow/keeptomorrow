import { describe, expect, it } from "vitest";
import { LOCALES } from "../src/email";
import { CONSENT, CONSENT_BY_LOCALE, mailbox } from "../src/trusted";
import { call, DAY, lastToken, mail, newDevice, request, SITE, sql, withTrusted } from "./helpers";

const setTrusted = (device: { id: string; secret: string }, email: string, name?: string | null, locale?: string) =>
  call("PUT", `/api/devices/${device.id}/trusted`, locale === undefined ? { email, name } : { email, name, locale }, device.secret);

describe("trusted person", () => {
  it("emails a confirm link and keeps the address unconfirmed", async () => {
    const device = await newDevice();
    expect(await setTrusted(device, " Sam@Example.com ", "Alex")).toEqual({ status: 200, body: { ok: true } });
    expect(mail.sent).toHaveLength(1);
    const [email] = mail.sent;
    expect(email).toMatchObject({
      from: "KeepTomorrow <hello@keeptomorrow.app>",
      to: ["sam@example.com"],
      subject: "Someone asked you to be their trusted person",
    });
    expect(email.text).toContain(`${SITE}/confirm?token=${lastToken()}`);
    expect(email.text).toContain("self-exclusion tool");
    expect(email.text).not.toContain("Alex"); // anyone can type in an address, so no name before they agree
    const { body } = await call("GET", `/api/devices/${device.id}`, undefined, device.secret);
    expect(body.trusted).toEqual({ email: "sam@example.com", name: "Alex", confirmed: false });
  });

  it("checks the address and the name", async () => {
    const device = await newDevice();
    for (const email of ["", "sam", "sam@", "@example.com", "sam@example", "sam smith@example.com", "<sam@example.com>", `${"s".repeat(250)}@example.com`]) {
      expect((await setTrusted(device, email)).body, email).toEqual({ error: "invalid email" });
    }
    for (const name of ["visit spam.example", "x".repeat(41), "Alex\nBuy now", "<b>Alex</b>", "R2D2"]) {
      expect((await setTrusted(device, "sam@example.com", name)).body, name).toEqual({ error: "invalid name" });
    }
    expect(mail.sent).toHaveLength(0);
    for (const name of [null, "", "Anne-Marie", "José", "O'Brien"]) {
      expect((await setTrusted(device, `${mail.sent.length}@example.com`, name)).status, String(name)).toBe(200);
    }
  });

  it("is only for trusted-person locks", async () => {
    const device = await newDevice("android", "waiting");
    expect((await setTrusted(device, "sam@example.com")).status).toBe(409);
    expect(mail.sent).toHaveLength(0);
  });

  it("confirms only by POST with a valid token, and stores the consent", async () => {
    const device = await newDevice();
    await setTrusted(device, "sam@example.com");
    const token = lastToken();
    expect((await request(`/api/trusted/confirm?token=${token}`)).status).toBe(404);
    expect((await call("POST", "/api/trusted/confirm", {})).body).toEqual({ error: "invalid token" });
    expect((await call("POST", "/api/trusted/confirm", { token: "f".repeat(64) })).body).toEqual({ error: "link not valid" });
    expect(await sql("SELECT confirmed_at FROM trusted_people").first("confirmed_at")).toBeNull();

    expect(await call("POST", "/api/trusted/confirm", { token })).toEqual({ status: 200, body: { ok: true } });
    expect((await call("POST", "/api/trusted/confirm", { token })).status).toBe(200);
    const row = await sql("SELECT confirmed_at, consent FROM trusted_people").first<{ confirmed_at: number; consent: string }>();
    expect(Date.now() - row!.confirmed_at).toBeLessThan(60_000);
    expect(row!.consent).toBe(CONSENT);
    expect((await call("GET", `/api/devices/${device.id}`, undefined, device.secret)).body.trusted.confirmed).toBe(true);
  });

  it("stores the words the confirm page shows in every language", async () => {
    for (const locale of LOCALES) {
      const path = locale === "en" ? "/confirm" : `/${locale}/confirm`;
      expect(await (await request(path)).text(), path).toContain(CONSENT_BY_LOCALE[locale]);
    }
  });

  it("sends localized emails, stores exact localized consent, and honors language switch on /confirm", async () => {
    const device = await newDevice("windows");
    expect((await setTrusted(device, "sam@example.com", "Alex", "de-DE")).status).toBe(200);
    expect(mail.sent[0].subject).toBe("Jemand hat dich als Vertrauensperson angefragt");
    expect(mail.sent[0].text).toContain(`${SITE}/de/confirm?token=${lastToken()}`);

    const token = lastToken();
    await call("POST", `/api/devices/${device.id}/events`, { type: "unlock_requested", days: 30 }, device.secret);
    expect((await call("POST", "/api/trusted/confirm", { token, locale: "de" })).status).toBe(200);
    const row = await sql("SELECT consent, locale FROM trusted_people").first<{ consent: string; locale: string }>();
    expect(row).toEqual({ consent: CONSENT_BY_LOCALE.de, locale: "de" });
    expect(mail.sent[1].subject).toBe("Eine Entsperrung wurde angefordert");
    expect(mail.sent[1].text).toContain("auf dem Computer von Alex".slice(4));
    expect(mail.sent[1].text).toContain(`${SITE}/de/stop?token=${token}`);

    // If a Russian user invited a Danish-speaking friend who switches to /da/confirm, store Danish consent and send Danish alerts.
    const other = await newDevice("android");
    mail.sent = [];
    expect((await setTrusted(other, "kim@example.com", "Alex", "ru")).status).toBe(200);
    expect(mail.sent[0].text).toContain(`${SITE}/ru/confirm?token=${lastToken()}`);
    const otherToken = lastToken();
    expect((await call("POST", "/api/trusted/confirm", { token: otherToken, locale: "da" })).status).toBe(200);
    const switched = await sql("SELECT consent, locale FROM trusted_people WHERE token = ?", otherToken).first<{
      consent: string;
      locale: string;
    }>();
    expect(switched).toEqual({ consent: CONSENT_BY_LOCALE.da, locale: "da" });
    mail.sent = [];
    expect((await call("DELETE", `/api/devices/${other.id}`, undefined, other.secret)).status).toBe(200);
    expect(mail.sent[0].subject).toBe("Låsen blev fjernet");
    expect(mail.sent[0].text).toContain("Alex' telefon");
  });

  it("invalidates the old link when the trusted person is replaced", async () => {
    const device = await newDevice();
    await setTrusted(device, "sam@example.com");
    const old = lastToken();
    await setTrusted(device, "kim@example.com");
    expect((await call("POST", "/api/trusted/confirm", { token: old })).status).toBe(404);
    expect((await call("POST", "/api/trusted/confirm", { token: lastToken() })).status).toBe(200);
    const { body } = await call("GET", `/api/devices/${device.id}`, undefined, device.secret);
    expect(body.trusted).toMatchObject({ email: "kim@example.com", confirmed: true });
  });

  it("deletes a confirmed trusted person's address when they're replaced", async () => {
    const device = await withTrusted();
    await setTrusted(device, "kim@example.com");
    const emails = (await sql("SELECT email FROM trusted_people").all()).results.map((r) => r.email);
    expect(emails).toEqual(["kim@example.com"]);
  });

  it("keeps a confirmed trusted person when their address comes again, and only changes the name", async () => {
    const device = await withTrusted();
    mail.sent = [];
    await sql("UPDATE confirm_emails SET count = 50").run(); // even at the daily cap
    expect((await setTrusted(device, "sam@example.com", "Alexander")).status).toBe(200);
    expect(mail.sent).toHaveLength(0);
    const { body } = await call("GET", `/api/devices/${device.id}`, undefined, device.secret);
    expect(body.trusted).toEqual({ email: "sam@example.com", name: "Alexander", confirmed: true });
  });

  it("ends the old trusted person even when the new one's confirm email can't go out", async () => {
    const device = await withTrusted();
    await sql("UPDATE confirm_emails SET count = 50").run();
    expect((await setTrusted(device, "kim@example.com")).status).toBe(429);
    expect((await call("GET", `/api/devices/${device.id}`, undefined, device.secret)).body.trusted).toBeNull();
    expect(await sql("SELECT count(*) AS n FROM trusted_people").first("n")).toBe(0);
  });

  it("tells them once about an unlock requested before they confirmed", async () => {
    const device = await newDevice();
    await setTrusted(device, "sam@example.com", "Alex");
    const token = lastToken();
    await call("POST", `/api/devices/${device.id}/events`, { type: "unlock_requested", days: 30 }, device.secret);
    expect(mail.sent).toHaveLength(1); // no one agreed to hear about it yet

    mail.failing = true;
    expect(await call("POST", "/api/trusted/confirm", { token })).toEqual({ status: 502, body: { error: "email not sent" } });
    expect((await call("GET", `/api/devices/${device.id}`, undefined, device.secret)).body.trusted.confirmed).toBe(false);
    mail.failing = false;
    expect((await call("POST", "/api/trusted/confirm", { token })).status).toBe(200);
    expect((await call("POST", "/api/trusted/confirm", { token })).status).toBe(200);
    expect(mail.sent.map((m) => m.subject)).toEqual(["Someone asked you to be their trusted person", "An unlock was requested"]);
    expect(mail.sent[1].text).toContain("Alex's phone");
    expect(mail.sent[1].text).toContain("30-day wait");
  });

  it("stops emails and deletes the address", async () => {
    const device = await withTrusted();
    expect((await call("POST", "/api/trusted/stop", { token: "nope" })).status).toBe(400);
    expect(await call("POST", "/api/trusted/stop", { token: device.token })).toEqual({ status: 200, body: { ok: true } });
    expect(await sql("SELECT count(*) AS n FROM trusted_people").first("n")).toBe(0);
    expect((await call("GET", `/api/devices/${device.id}`, undefined, device.secret)).body.trusted).toBeNull();
    expect(await call("POST", "/api/trusted/stop", { token: device.token })).toEqual({ status: 404, body: { error: "link not valid" } });
  });

  it("can't be confirmed after the lock was removed, and loses the name", async () => {
    const device = await newDevice();
    await setTrusted(device, "sam@example.com", "Alex");
    await call("DELETE", `/api/devices/${device.id}`, undefined, device.secret);
    expect((await call("POST", "/api/trusted/confirm", { token: lastToken() })).status).toBe(404);
    // The unconfirmed address stays until the 7-day cleanup, so the confirm-email limits hold.
    expect(await sql("SELECT device_id, name, active FROM trusted_people").first()).toEqual({ device_id: null, name: null, active: 0 });
  });

  it("limits confirm emails per device", async () => {
    const device = await newDevice();
    for (let i = 0; i < 5; i++) expect((await setTrusted(device, `person${i}@example.com`)).status).toBe(200);
    expect(await setTrusted(device, "person5@example.com")).toEqual({
      status: 429,
      body: { error: "too many confirm emails, try again tomorrow" },
    });
    expect(mail.sent).toHaveLength(5);
    await sql("UPDATE trusted_people SET created_at = created_at - ?", DAY).run();
    expect((await setTrusted(device, "person5@example.com")).status).toBe(200);
  });

  it("limits confirm emails per address, across devices and removed locks", async () => {
    for (let i = 0; i < 3; i++) {
      const device = await newDevice();
      expect((await setTrusted(device, "sam@example.com")).status).toBe(200);
      await call("DELETE", `/api/devices/${device.id}`, undefined, device.secret);
    }
    const device = await newDevice();
    expect((await setTrusted(device, "sam@example.com")).status).toBe(429);
    expect((await setTrusted(device, "kim@example.com")).status).toBe(200);
    expect(mail.sent.filter((m) => m.to[0] === "sam@example.com")).toHaveLength(3);
  });

  it("counts the per-address limit per mailbox, without +tags or Gmail's dots", async () => {
    expect(mailbox("sam+work@example.com")).toBe("sam@example.com");
    expect(mailbox("s.a.m+1@googlemail.com")).toBe("sam@gmail.com");
    expect(mailbox("s.am@example.com")).toBe("s.am@example.com");
    for (const email of ["sam+1@gmail.com", "s.am@gmail.com", "sam@googlemail.com"]) {
      expect((await setTrusted(await newDevice(), email)).status, email).toBe(200);
    }
    expect((await setTrusted(await newDevice(), "sa.m+2@gmail.com")).status).toBe(429);
    expect((await setTrusted(await newDevice(), "sam@example.com")).status).toBe(200);
  });

  it("caps confirm emails per day in all, also when addresses are stopped", async () => {
    const today = Math.floor(Date.now() / DAY);
    await sql("INSERT INTO confirm_emails (day, count) VALUES (?, 48)", today).run();
    await setTrusted(await newDevice(), "sam@example.com");
    await call("POST", "/api/trusted/stop", { token: lastToken() });
    await setTrusted(await newDevice(), "kim@example.com");
    expect(await sql("SELECT count FROM confirm_emails WHERE day = ?", today).first("count")).toBe(50);
    expect(await setTrusted(await newDevice(), "lee@example.com")).toEqual({
      status: 429,
      body: { error: "too many confirm emails, try again tomorrow" },
    });
    expect(mail.sent).toHaveLength(2);
  });

  it("answers 502 and keeps nothing when the email fails", async () => {
    const device = await newDevice();
    mail.failing = true;
    expect(await setTrusted(device, "sam@example.com")).toEqual({ status: 502, body: { error: "email not sent" } });
    expect(await sql("SELECT count(*) AS n FROM trusted_people").first("n")).toBe(0);
    expect(await sql("SELECT count(*) AS n FROM confirm_emails").first("n")).toBe(0);
  });
});
