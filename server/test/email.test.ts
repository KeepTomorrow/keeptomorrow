import { env } from "cloudflare:workers";
import { describe, expect, it, vi } from "vitest";
import {
  checkInsStoppedEmail,
  confirmEmail,
  LOCALES,
  lockRemovedEmail,
  normalizeLocale,
  offAlertsEmail,
  protectionOffEmail,
  send,
  unlockRequestedEmail,
  type Locale,
  type Platform,
} from "../src/email";
import { call, mail } from "./helpers";

const message = { subject: "Test", text: `Hi,\n\nhttps://keeptomorrow.app/confirm?token=${"a".repeat(64)}` };

const FORBIDDEN: Record<Locale, RegExp> = {
  en: /\b(treatment|therapy|therapeutic|relapse prevention|cure|guarantee[sd]?)\b/i,
  de: /\b(behandlung|therapie|therapeutisch\w*|rückfallprävention|heilung|heilt|garantiert\w*)\b/i,
  da: /\b(behandling|terapi|terapeutisk\w*|tilbagefaldsforebyggelse|helbredelse|helbreder|garanterer)\b/i,
  es: /\b(tratamiento|terapia|terapéutic\w*|prevención de recaídas|cura\b|curación|garantiza\w*)\b/i,
  fr: /\b(traitement|thérapie|thérapeutique\w*|prévention des rechutes|guérison|guérit|garantit|garantissent)\b/i,
  it: /\b(trattamento|terapia|terapeutic\w*|prevenzione delle ricadute|guarigione|guarisce|garantisce|garantiscono)\b/i,
  pt: /\b(tratamento|terapia|terapêutic\w*|prevenção de recaídas|cura\b|curar|garante\w*)\b/i,
  nl: /\b(behandeling|therapie|therapeutisch\w*|terugvalpreventie|genezing|geneest|garandeert|garanderen)\b/i,
  sv: /\b(behandling|terapi|terapeutisk\w*|återfallsprevention|botemedel|botar|garanterar)\b/i,
  nb: /\b(behandling|terapi|terapeutisk\w*|tilbakefallsforebygging|helbredelse|helbreder|garanterer)\b/i,
  fi: /\b(hoito|hoitoa|hoitoon|terapia|terapiaa|terapian|terapeuttin\w*|parantaa|parannuskeino|takaa)\b/i,
  pl: /\b(leczeni\w*|terapi\w*|terapeutyczn\w*|wylecz\w*|uzdrowi\w*|gwarantuj\w*)\b/i,
  cs: /\b(léčb\w*|léčen\w*|terapi\w*|terapeutick\w*|vyléč\w*|zaručuj\w*|garantuj\w*)\b/i,
  tr: /\b(tedavi\w*|terapi\w*|iyileştir\w*|garanti ed\w*)\b/i,
  ru: /(?:^|[^\w\u0400-\u04ff])(лечени[еяюй]|терапи[яиюей]|терапевтическ\w*|исцелени[ея]|вылечит\w*|гарантиру\w*)(?=$|[^\w\u0400-\u04ff])/i,
  uk: /(?:^|[^\w\u0400-\u04ff])(лікуванн\w*|терапі\w*|терапевтич\w*|виліку\w*|зцілен\w*|гаранту\w*)(?=$|[^\w\u0400-\u04ff])/i,
};

describe("sending email", () => {
  it("goes through Resend without DEV_LOG_EMAIL, as on the real server", async () => {
    expect(await send({ ...env, DEV_LOG_EMAIL: undefined }, "sam@example.com", message)).toBe(true);
    expect(mail.sent).toMatchObject([{ to: ["sam@example.com"], subject: "Test", text: message.text }]);
  });

  it("only logs it for local testing when DEV_LOG_EMAIL is 1", async () => {
    const log = vi.spyOn(console, "log").mockImplementation(() => {});
    expect(await send({ ...env, DEV_LOG_EMAIL: "1" }, "sam@example.com", message)).toBe(true);
    expect(mail.sent).toHaveLength(0);
    expect(log).toHaveBeenCalledWith(`Email to sam@example.com: Test\n\n${message.text}`);
  });

  it("supports ios and macos device registration and platform wording", async () => {
    for (const [platform, label] of [
      ["ios", "iPhone or iPad"],
      ["macos", "Mac"],
    ] as const) {
      const res = await call("POST", "/api/devices", { platform, mode: "trusted" });
      expect(res.status, platform).toBe(201);
      expect(confirmEmail(env, "a".repeat(64), platform).text).toContain(label);
    }
  });

  it("normalizes BCP 47 locale tags with safe English fallback", () => {
    expect(normalizeLocale("de-AT")).toBe("de");
    expect(normalizeLocale("da_DK")).toBe("da");
    expect(normalizeLocale("RU-ru")).toBe("ru");
    expect(normalizeLocale("en-GB")).toBe("en");
    expect(normalizeLocale("fr-CA")).toBe("fr");
    expect(normalizeLocale("pt-BR")).toBe("pt");
    expect(normalizeLocale("no-NO")).toBe("nb");
    expect(normalizeLocale("uk_UA")).toBe("uk");
    expect(normalizeLocale("ja")).toBe("en");
    expect(normalizeLocale(null)).toBe("en");
    expect(normalizeLocale(undefined)).toBe("en");
  });

  it("renders all 6 templates cleanly across all 16 locales without em dashes or medical claims", () => {
    const token = "a".repeat(64);
    const platforms: Platform[] = ["android", "windows", "ios", "macos"];
    const readyAt = Date.UTC(2027, 0, 15);

    for (const locale of LOCALES) {
      const prefix = locale === "en" ? "" : `/${locale}`;
      for (const platform of platforms) {
        const named = { email: "sam@example.com", name: "Alex", token, locale };
        const unnamed = { email: "sam@example.com", name: null, token, locale };
        const confirm = confirmEmail(env, token, platform, locale);
        expect(confirm.text, `${locale}/${platform} confirm link`).toContain(`${env.SITE_URL}${prefix}/confirm?token=${token}`);
        expect(confirm.text).not.toContain("Alex");

        const all = [
          confirm,
          unlockRequestedEmail(env, named, platform, 30, readyAt),
          unlockRequestedEmail(env, unnamed, platform, 0, readyAt),
          lockRemovedEmail(named, platform),
          lockRemovedEmail(unnamed, platform),
          checkInsStoppedEmail(env, named, platform),
          checkInsStoppedEmail(env, unnamed, platform),
          protectionOffEmail(env, named, platform, 420),
          offAlertsEmail(env, named, platform),
        ];

        for (const msg of all) {
          expect(msg.subject.trim().length, `${locale}/${platform} subject`).toBeGreaterThan(0);
          expect(msg.text, `${locale}/${platform} em dash`).not.toContain("\u2014");
          expect(msg.subject, `${locale}/${platform} subject em dash`).not.toContain("\u2014");
          expect(msg.text, `${locale}/${platform} forbidden`).not.toMatch(FORBIDDEN[locale]);
          expect(msg.subject, `${locale}/${platform} subject forbidden`).not.toMatch(FORBIDDEN[locale]);
        }
        expect(unlockRequestedEmail(env, named, platform, 30, readyAt).text).toContain(`${env.SITE_URL}${prefix}/stop?token=${token}`);
      }
    }

    // Native grammar spot-checks: Russian plurals and Danish genitives.
    const ruPerson = { email: "sam@example.com", name: "Анна", token, locale: "ru" as const };
    expect(unlockRequestedEmail(env, ruPerson, "android", 1, readyAt).text).toContain("1 день");
    expect(unlockRequestedEmail(env, ruPerson, "android", 3, readyAt).text).toContain("3 дня");
    expect(unlockRequestedEmail(env, ruPerson, "android", 30, readyAt).text).toContain("30 дней");
    expect(protectionOffEmail(env, ruPerson, "android", 21 * 60).text).toContain("21 час");
    expect(protectionOffEmail(env, ruPerson, "android", 22 * 60).text).toContain("22 часа");
    expect(protectionOffEmail(env, ruPerson, "android", 7 * 60).text).toContain("7 часов");

    expect(lockRemovedEmail({ email: "sam@example.com", name: "Alex", token, locale: "da" }, "android").text).toContain("Alex' telefon");
    expect(lockRemovedEmail({ email: "sam@example.com", name: "Anna", token, locale: "da" }, "android").text).toContain("Annas telefon");
  });
});
