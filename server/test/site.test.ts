import { env } from "cloudflare:workers";
import { describe, expect, it } from "vitest";
import { checkInsStoppedEmail, confirmEmail, lockRemovedEmail, unlockRequestedEmail } from "../src/email";
import { request } from "./helpers";

describe("website", () => {
  it("offers both ways to install Android and keeps Windows downloads behind the release check", async () => {
    const home = await (await request("/")).text();
    expect(home).toContain('href="/get-android">Download for Android');
    expect(home).toMatch(/<template data-windows-download>\s*<a[^>]+href="\/download\/windows"/);
    const chooser = await request("/get-android");
    expect(chooser.status).toBe(200);
    const page = await chooser.text();
    expect(page).toContain('href="/download">Download the Android app (APK)');
    expect(page).toMatch(/<template data-windows-download>\s*<a[^>]+href="\/download\/phone-setup"/);
    expect(page).toContain('href="/android-setup"');
  });

  it("serves the pages the emails link to without .html", async () => {
    for (const path of ["/confirm", "/stop"]) {
      const response = await request(`${path}?token=${"a".repeat(64)}`);
      expect(response.status, path).toBe(200);
      expect(response.headers.get("Content-Type")).toContain("text/html");
    }
  });

  it("serves the 404 page for unknown pages", async () => {
    const response = await request("/no-such-page");
    expect(response.status).toBe(404);
    expect(await response.text()).toContain("This page doesn’t exist");
  });

  it("explains which trusted-person emails include a stop link", async () => {
    const person = { name: null, email: "sam@example.com", token: "a".repeat(64) };
    const link = `${env.SITE_URL}/stop?token=${person.token}`;
    expect(confirmEmail(env, person.token, "android").text).not.toContain(link);
    expect(lockRemovedEmail(person, "android").text).not.toContain(link);
    expect(unlockRequestedEmail(env, person, "android", 30, Date.now()).text).toContain(link);
    expect(checkInsStoppedEmail(env, person, "android").text).toContain(link);

    for (const path of ["/privacy", "/terms"]) {
      const page = await (await request(path)).text();
      expect(page).toContain("Emails about an unlock request or missed check-ins include a stop link.");
      expect(page).not.toMatch(/link in (any|every) email|invitation includes a stop link/i);
    }
  });

  it("sends security headers on website pages", async () => {
    const response = await request("/");
    expect(response.status).toBe(200);
    expect(response.headers.get("Content-Security-Policy")).toContain("frame-ancestors 'none'");
    expect(response.headers.get("X-Content-Type-Options")).toBe("nosniff");
    expect(response.headers.get("X-Frame-Options")).toBe("DENY");
    expect(response.headers.get("Referrer-Policy")).toBe("no-referrer");
  });
});
