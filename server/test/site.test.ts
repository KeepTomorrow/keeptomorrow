import { env } from "cloudflare:workers";
import { describe, expect, it } from "vitest";
import { checkInsStoppedEmail, confirmEmail, lockRemovedEmail, offAlertsEmail, protectionOffEmail, unlockRequestedEmail } from "../src/email";
import { request } from "./helpers";

describe("website", () => {
  it("offers both ways to install Android and links the Windows downloads without a script", async () => {
    const home = await (await request("/")).text();
    expect(home).toContain('id="level-cta" href="/get-android"');
    expect(home).toMatch(/<span data-windows-download>\s*<a[^>]+href="\/download\/windows"/);
    expect(home).not.toContain('id="donations"');
    const chooser = await request("/get-android");
    expect(chooser.status).toBe(200);
    const page = await chooser.text();
    expect(page).toContain('href="/download">Download the Android app (APK)');
    expect(page).toMatch(/<p data-windows-download[^>]*>\s*<a[^>]+href="\/download\/phone-setup"/);
    expect(page).toContain('href="/android-setup"');
    // Search engines may not request /download, so a link that waits for that check stays invisible to them.
    for (const path of ["/", "/windows", "/get-android", "/android-setup"]) {
      expect(await (await request(path)).text(), path).not.toContain("<template");
    }
  });

  it("serves the pages the emails link to without .html across all 16 locales", async () => {
    for (const prefix of ["", "/de", "/da", "/es", "/fr", "/it", "/pt", "/nl", "/sv", "/nb", "/fi", "/pl", "/cs", "/tr", "/ru", "/uk"]) {
      const lang = prefix ? prefix.slice(1) : "en";
      for (const page of ["/confirm", "/stop"]) {
        const path = `${prefix}${page}`;
        const response = await request(`${path}?token=${"a".repeat(64)}`);
        expect(response.status, path).toBe(200);
        expect(response.headers.get("Content-Type")).toContain("text/html");
        const html = await response.text();
        expect(html, path).toContain(`<html lang="${lang}">`);
        expect(html, path).toContain('<meta name="robots" content="noindex">');
        expect(html, path).toContain('<script src="/i18n.js" defer></script>');
        expect(html, path).toContain('<script src="/trusted.js" defer></script>');
      }
    }
    const sitemapXml = await (await request("/sitemap.xml")).text();
    expect(sitemapXml).not.toContain("/confirm");
    expect(sitemapXml).not.toContain("/stop");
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
    expect(protectionOffEmail(env, person, "android", 400).text).toContain(link);
    expect(offAlertsEmail(env, person, "android").text).toContain(link);

    for (const path of ["/privacy", "/terms"]) {
      const page = await (await request(path)).text();
      expect(page).toContain("Emails about an unlock request, missed check-ins or protection being off include a stop link.");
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

  it("serves SEO metadata, FAQ, sitemap and robots.txt", async () => {
    const home = await (await request("/")).text();
    expect(home).toContain('<link rel="canonical" href="https://keeptomorrow.app/">');
    expect(home).toContain('"@type": "SoftwareApplication"');
    expect(home).toContain("What makes KeepTomorrow different");

    const faq = await request("/faq");
    expect(faq.status).toBe(200);
    expect(faq.headers.get("Content-Type")).toContain("text/html");
    const faqHtml = await faq.text();
    expect(faqHtml).toContain('<link rel="canonical" href="https://keeptomorrow.app/faq">');
    expect(faqHtml).toContain('"@type": "FAQPage"');

    const sitemap = await request("/sitemap.xml");
    expect(sitemap.status).toBe(200);
    const sitemapXml = await sitemap.text();
    expect(sitemapXml).toContain("https://keeptomorrow.app/faq");
    expect(sitemapXml).toContain("https://keeptomorrow.app/android-setup");
    expect(sitemapXml).toContain("https://keeptomorrow.app/windows");
    expect(sitemapXml).toContain("https://keeptomorrow.app/compare");
    expect(sitemapXml).toContain("https://keeptomorrow.app/block-gambling-sites");
    expect(sitemapXml).toContain("https://keeptomorrow.app/block-skin-gambling");
    expect(sitemapXml).toContain("https://keeptomorrow.app/for-therapists");
    expect(sitemapXml).not.toContain("/impressum");

    for (const [path, marker] of [
      ["/windows", '"@type": "SoftwareApplication"'],
      ["/compare", '"@type": "BreadcrumbList"'],
      ["/block-gambling-sites", '"@type": "BreadcrumbList"'],
      ["/block-skin-gambling", '"@type": "BreadcrumbList"'],
      ["/for-therapists", '"@type": "BreadcrumbList"'],
    ]) {
      const res = await request(path);
      expect(res.status, path).toBe(200);
      const html = await res.text();
      expect(html).toContain(`<link rel="canonical" href="https://keeptomorrow.app${path}">`);
      expect(html).toContain(marker);
    }

    const robots = await request("/robots.txt");
    expect(robots.status).toBe(200);
    const robotsTxt = await robots.text();
    expect(robotsTxt).toContain("Sitemap: https://keeptomorrow.app/sitemap.xml");
    expect(robotsTxt).toContain("Disallow: /api/");

    const support = await request("/support");
    expect(support.status).toBe(200);
    const supportHtml = await support.text();
    expect(supportHtml).toContain("What KeepTomorrow costs");
    expect(supportHtml).toContain("Anonymous");
    expect(supportHtml).toContain("https://donate.stripe.com/3cIaEW9egd962y93DTaIM00");
    expect(supportHtml).not.toContain("ko-fi.com");
  });

  it("presents the Light, Standard and Strict restriction levels and comparison table", async () => {
    const home = await (await request("/")).text();
    expect(home).toContain('id="levels"');
    expect(home).toContain('data-level-stop="0"');
    expect(home).toContain('src="/levels.js"');
    expect(home).toContain("Light");
    expect(home).toContain("Standard");
    expect(home).toContain("Strict");
    expect(home).toContain("Downgrading or removing a Standard or Strict lock requires your PIN or waiting period.");

    const levelsJs = await request("/levels.js");
    expect(levelsJs.status).toBe(200);
    expect(await levelsJs.text()).toContain("data-level-stop");

    const faq = await (await request("/faq")).text();
    expect(faq).toContain('id="restriction-levels"');
  });

  it("serves all 16 localized languages with hreflang, searchable flag switcher, flags, and i18n.js", async () => {
    const i18nJs = await request("/i18n.js");
    expect(i18nJs.status).toBe(200);
    const i18nBody = await i18nJs.text();
    for (const code of ["en", "de", "da", "es", "fr", "it", "pt", "nl", "sv", "nb", "fi", "pl", "cs", "tr", "ru", "uk"]) {
      expect(i18nBody).toContain(`"${code}"`);
    }

    const flag = await request("/flags/pl.svg");
    expect(flag.status).toBe(200);
    expect(await flag.text()).toContain("<svg");

    for (const [code, subpage, marker] of [
      ["de", "/de/for-therapists", 'lang="de"'],
      ["da", "/da/get-android", 'lang="da"'],
      ["es", "/es/for-therapists", 'lang="es"'],
      ["fr", "/fr/compare", 'lang="fr"'],
      ["pl", "/pl/windows", 'lang="pl"'],
      ["uk", "/uk/for-therapists", 'lang="uk"'],
      ["ru", "/ru/windows", 'lang="ru"'],
    ] as const) {
      const homeRes = await request(`/${code}/`);
      expect(homeRes.status, `/${code}/`).toBe(200);
      expect(homeRes.headers.get("Content-Type")).toContain("text/html");
      const homeHtml = await homeRes.text();
      expect(homeHtml).toContain(`<html lang="${code}">`);
      expect(homeHtml).toContain(`<link rel="canonical" href="https://keeptomorrow.app/${code}/">`);
      expect(homeHtml).toContain('<link rel="alternate" hreflang="x-default" href="https://keeptomorrow.app/">');
      expect(homeHtml).toContain('class="lang-switch"');
      expect(homeHtml).toContain('class="lang-search"');
      expect(homeHtml).toContain('/flags/');
      expect(homeHtml).toContain('<script src="/i18n.js" defer></script>');
      expect(homeHtml).toContain(`href="/${code}/get-android"`);

      const subRes = await request(subpage);
      expect(subRes.status, subpage).toBe(200);
      const subHtml = await subRes.text();
      expect(subHtml).toContain(marker);
      expect(subHtml).toContain(`<link rel="canonical" href="https://keeptomorrow.app${subpage}">`);
    }

    const sitemapXml = await (await request("/sitemap.xml")).text();
    expect(sitemapXml).toContain('xmlns:xhtml="http://www.w3.org/1999/xhtml"');
    for (const loc of [
      "https://keeptomorrow.app/de/",
      "https://keeptomorrow.app/da/",
      "https://keeptomorrow.app/es/",
      "https://keeptomorrow.app/fr/",
      "https://keeptomorrow.app/pl/",
      "https://keeptomorrow.app/uk/",
      "https://keeptomorrow.app/ru/",
      "https://keeptomorrow.app/de/for-therapists",
      "https://keeptomorrow.app/pl/for-therapists",
      "https://keeptomorrow.app/uk/for-therapists",
    ]) {
      expect(sitemapXml).toContain(loc);
    }
  });
});
