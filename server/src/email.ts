import type { Env } from "./env";
import {
  extraCheckInsStoppedEmail,
  extraConfirmEmail,
  extraLockRemovedEmail,
  extraOffAlertsEmail,
  extraProtectionOffEmail,
  extraUnlockRequestedEmail,
  type ExtraEmailContext,
  type ExtraLocale,
} from "./email-locales";

export type Locale =
  | "en"
  | "de"
  | "da"
  | "es"
  | "fr"
  | "it"
  | "pt"
  | "nl"
  | "sv"
  | "nb"
  | "fi"
  | "pl"
  | "cs"
  | "tr"
  | "ru"
  | "uk";
export const LOCALES: readonly Locale[] = [
  "en",
  "de",
  "da",
  "es",
  "fr",
  "it",
  "pt",
  "nl",
  "sv",
  "nb",
  "fi",
  "pl",
  "cs",
  "tr",
  "ru",
  "uk",
];

/** Normalizes an optional BCP 47 tag (e.g. "de-AT", "no-NO", "ru_RU") to a supported server locale. */
export function normalizeLocale(input: unknown): Locale {
  if (typeof input !== "string") return "en";
  const raw = input.trim().toLowerCase().split(/[-_]/)[0];
  const base = raw === "no" ? "nb" : raw;
  return (LOCALES as readonly string[]).includes(base) ? (base as Locale) : "en";
}

/** A trusted person, as the emails need them. `name` is the user's first name, if they chose one. */
export interface Recipient {
  email: string;
  name: string | null;
  token: string;
  locale?: Locale;
}

export type Platform = "android" | "windows" | "ios" | "macos";

export interface Email {
  subject: string;
  text: string;
}

const INTL_LOCALE: Record<Locale, string> = {
  en: "en-GB",
  de: "de-DE",
  da: "da-DK",
  es: "es-ES",
  fr: "fr-FR",
  it: "it-IT",
  pt: "pt-PT",
  nl: "nl-NL",
  sv: "sv-SE",
  nb: "nb-NO",
  fi: "fi-FI",
  pl: "pl-PL",
  cs: "cs-CZ",
  tr: "tr-TR",
  ru: "ru-RU",
  uk: "uk-UA",
};

const GREETING: Record<"en" | "de" | "da" | "ru", string> = {
  en: "Hi,",
  de: "Hallo,",
  da: "Hej,",
  ru: "Здравствуйте,",
};

const isExtra = (locale: Locale): locale is ExtraLocale =>
  locale !== "en" && locale !== "de" && locale !== "da" && locale !== "ru";

const extraCtx = (env: Env, locale: Locale, token: string): ExtraEmailContext => ({
  confirmUrl: `${siteUrl(env, locale, "/confirm")}?token=${token}`,
  stopUrl: `${siteUrl(env, locale, "/stop")}?token=${token}`,
  date: (ms: number) => date(ms, locale),
});

/** Sends a plain-text email through Resend's HTTP API. Returns false if it wasn't accepted. */
export async function send(env: Env, to: string, email: Email): Promise<boolean> {
  if (env.DEV_LOG_EMAIL === "1") {
    console.log(`Email to ${to}: ${email.subject}\n\n${email.text}`);
    return true;
  }
  try {
    const response = await fetch("https://api.resend.com/emails", {
      method: "POST",
      headers: { Authorization: `Bearer ${env.RESEND_API_KEY}`, "Content-Type": "application/json" },
      body: JSON.stringify({ from: env.EMAIL_FROM, to: [to], ...email }),
    });
    if (response.ok) return true;
    console.error(`Resend answered ${response.status}`);
  } catch (error) {
    console.error("Resend unreachable", error);
  }
  return false;
}

const email = (locale: "en" | "de" | "da" | "ru", subject: string, ...paragraphs: string[]): Email => ({
  subject,
  text: [GREETING[locale], ...paragraphs, "KeepTomorrow"].join("\n\n"),
});

const siteUrl = (env: Env, locale: Locale, path: string) =>
  locale === "en" ? `${env.SITE_URL}${path}` : `${env.SITE_URL}/${locale}${path}`;

const date = (ms: number, locale: Locale) =>
  new Date(ms).toLocaleDateString(INTL_LOCALE[locale], { day: "numeric", month: "long", year: "numeric", timeZone: "UTC" });

const ruPlural = (n: number, one: string, few: string, many: string) => {
  const abs = Math.abs(n);
  const mod10 = abs % 10;
  const mod100 = abs % 100;
  if (mod10 === 1 && mod100 !== 11) return `${n} ${one}`;
  if (mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14)) return `${n} ${few}`;
  return `${n} ${many}`;
};

const enKind = (platform: Platform) =>
  platform === "android" ? "phone" : platform === "ios" ? "iPhone or iPad" : platform === "macos" ? "Mac" : "computer";

const enTheirDevice = (to: Recipient, platform: Platform) =>
  to.name ? `${to.name}'s ${enKind(platform)}` : `the ${enKind(platform)} you're the trusted person for`;

const deKind = (platform: Platform): { nom: string; dat: string; rel: string; possDat: string } =>
  platform === "android"
    ? { nom: "das Handy", dat: "dem Handy", rel: "das", possDat: "ihrem Handy" }
    : platform === "ios"
      ? { nom: "das iPhone oder iPad", dat: "dem iPhone oder iPad", rel: "das", possDat: "ihrem iPhone oder iPad" }
      : platform === "macos"
        ? { nom: "der Mac", dat: "dem Mac", rel: "den", possDat: "ihrem Mac" }
        : { nom: "der Computer", dat: "dem Computer", rel: "den", possDat: "ihrem Computer" };

const deDeviceNom = (to: Recipient, platform: Platform) => {
  const k = deKind(platform);
  return to.name ? `${k.nom} von ${to.name}` : `${k.nom}, für ${k.rel} du Vertrauensperson bist`;
};

const deDeviceDat = (to: Recipient, platform: Platform) => {
  const k = deKind(platform);
  return to.name ? `${k.dat} von ${to.name}` : `${k.dat}, für ${k.rel} du Vertrauensperson bist`;
};

const daKind = (platform: Platform): { indef: string; def: string } =>
  platform === "android"
    ? { indef: "telefon", def: "telefonen" }
    : platform === "ios"
      ? { indef: "iPhone eller iPad", def: "iPhonen eller iPad'en" }
      : platform === "macos"
        ? { indef: "Mac", def: "Mac'en" }
        : { indef: "computer", def: "computeren" };

const daPossessive = (name: string) => (/[sxz]$/i.test(name) ? `${name}'` : `${name}s`);

const daTheirDevice = (to: Recipient, platform: Platform) => {
  const k = daKind(platform);
  return to.name ? `${daPossessive(to.name)} ${k.indef}` : `${k.def}, du er betroet person for`;
};

const ruKind = (platform: Platform): { nom: string; prep: string } =>
  platform === "android"
    ? { nom: "телефон", prep: "телефоне" }
    : platform === "ios"
      ? { nom: "iPhone или iPad", prep: "iPhone или iPad" }
      : platform === "macos"
        ? { nom: "Mac", prep: "Mac" }
        : { nom: "компьютер", prep: "компьютере" };

const ruDeviceNom = (to: Recipient, platform: Platform) => {
  const k = ruKind(platform);
  return to.name ? `${k.nom} пользователя ${to.name}` : `${k.nom}, для которого вы доверенное лицо`;
};

const ruDevicePrep = (to: Recipient, platform: Platform) => {
  const k = ruKind(platform);
  return to.name ? `${k.prep} пользователя ${to.name}` : `${k.prep}, для которого вы доверенное лицо`;
};

const capFirst = (s: string) => s[0].toUpperCase() + s.slice(1);

const stopLink = (env: Env, to: Recipient, locale: Locale) => {
  const url = `${siteUrl(env, locale, "/stop")}?token=${to.token}`;
  switch (locale) {
    case "de":
      return `Um diese E-Mails abzubestellen: ${url}`;
    case "da":
      return `For at stoppe disse e-mails: ${url}`;
    case "ru":
      return `Чтобы отказаться от этих писем: ${url}`;
    default:
      return `To stop these emails: ${url}`;
  }
};

// Anyone can type in an address, so this one carries no name or other text from the app.
export const confirmEmail = (env: Env, token: string, platform: Platform, locale: Locale = "en"): Email => {
  if (isExtra(locale)) return extraConfirmEmail(locale, platform, extraCtx(env, locale, token));
  const confirmUrl = `${siteUrl(env, locale, "/confirm")}?token=${token}`;
  switch (locale) {
    case "de": {
      const k = deKind(platform);
      return email(
        locale,
        "Jemand hat dich als Vertrauensperson angefragt",
        `Jemand richtet KeepTomorrow ein, ein Selbstsperre-Werkzeug, das Glücksspielseiten auf ${k.possDat} blockiert, und hat dich als Vertrauensperson angegeben.`,
        `Wenn du zustimmst, schreiben wir dir nur über die Sperre: wenn eine Entsperrung angefordert wird, wenn die Sperre aufgehoben wird, wenn sich ${k.nom} nicht mehr meldet und wenn der Schutz mehrere Stunden lang aus war. Niemals über besuchte Seiten.`,
        `Um zuzustimmen, öffne diesen Link:\n${confirmUrl}`,
        "Zum Schutz der Privatsphäre steht in dieser E-Mail kein Name. Nicht erwartet? Ignoriere sie einfach, dann löschen wir deine Adresse innerhalb von 7 Tagen.",
      );
    }
    case "da": {
      const k = daKind(platform);
      return email(
        locale,
        "Nogen har bedt dig om at være deres betroede person",
        `Nogen er ved at opsætte KeepTomorrow, et selvudelukkelsesværktøj der blokerer spillesider på deres ${k.indef}, og har bedt dig om at være deres betroede person.`,
        `Hvis du siger ja, sender vi dig kun e-mails om låsen: når der anmodes om oplåsning, når låsen fjernes, når deres ${k.indef} holder op med at tjekke ind, og når beskyttelsen har været slået fra i flere timer. Aldrig om, hvad de besøger.`,
        `For at give samtykke skal du åbne dette link:\n${confirmUrl}`,
        "Af hensyn til deres privatliv nævner denne e-mail ikke, hvem de er. Forventede du den ikke? Bare ignorer den, så sletter vi din adresse inden for 7 dage.",
      );
    }
    case "ru": {
      const k = ruKind(platform);
      return email(
        locale,
        "Вас попросили стать доверенным лицом",
        `Кто-то настраивает KeepTomorrow, инструмент самоограничения, который блокирует игорные сайты на их ${k.prep}, и указал вас как доверенное лицо.`,
        `Если вы согласитесь, мы будем писать только о блокировке: при запросе разблокировки, при снятии блокировки, если их ${k.nom} перестанет выходить на связь и если защита была отключена несколько часов. Никаких сведений о посещённых сайтах.`,
        `Чтобы подтвердить согласие, откройте эту ссылку:\n${confirmUrl}`,
        "Ради конфиденциальности в этом письме не указано имя. Не ожидали такого письма? Просто проигнорируйте его, и мы удалим ваш адрес в течение 7 дней.",
      );
    }
    default:
      return email(
        locale,
        "Someone asked you to be their trusted person",
        `Someone is setting up KeepTomorrow, a self-exclusion tool that blocks gambling sites on their ${enKind(platform)}, and asked you to be their trusted person.`,
        `If you agree, we'll email you only about the lock: when an unlock is requested, when the lock is removed, when their ${enKind(platform)} stops checking in, and when its protection was off for hours. Never about what they browse.`,
        `To agree, open this link:\n${confirmUrl}`,
        "For their privacy, this email doesn't say who they are. Not expecting it? Just ignore it, and we'll delete your address within 7 days.",
      );
  }
};

export const unlockRequestedEmail = (env: Env, to: Recipient, platform: Platform, days: number, readyAt: number): Email => {
  const locale = normalizeLocale(to.locale);
  if (isExtra(locale)) return extraUnlockRequestedEmail(locale, to, platform, days, readyAt, extraCtx(env, locale, to.token));
  switch (locale) {
    case "de": {
      const k = deKind(platform);
      return email(
        locale,
        "Eine Entsperrung wurde angefordert",
        `Auf ${deDeviceDat(to, platform)} wurde eine Entsperrung angefordert. ` +
          (days > 0
            ? `Sie öffnet sich am ${date(readyAt, locale)} ohne deine PIN, nach einer ${days}-tägigen Wartezeit.`
            : "Die Wartezeit ist abgelaufen, sodass jetzt ohne deine PIN entsperrt werden kann."),
        `Du kannst das hier nicht stoppen, aber jetzt weißt du Bescheid und kannst das Gespräch suchen. Die Anfrage kann auf ${k.dat} noch abgebrochen werden.`,
        stopLink(env, to, locale),
      );
    }
    case "da": {
      const k = daKind(platform);
      return email(
        locale,
        "Der er anmodet om oplåsning",
        `Der er anmodet om oplåsning på ${daTheirDevice(to, platform)}. ` +
          (days > 0
            ? `Den låser op uden din PIN-kode den ${date(readyAt, locale)}, efter ${days} ${days === 1 ? "dags" : "dages"} ventetid.`
            : "Ventetiden er ovre, så den kan låses op uden din PIN-kode nu."),
        `Du kan ikke stoppe det herfra, men nu ved du det og kan tage en snak om det. Anmodningen kan stadig annulleres på ${k.def}.`,
        stopLink(env, to, locale),
      );
    }
    case "ru": {
      const k = ruKind(platform);
      return email(
        locale,
        "Запрошена разблокировка",
        `На ${ruDevicePrep(to, platform)} запрошена разблокировка. ` +
          (days > 0
            ? `Она откроется без вашего ПИН-кода ${date(readyAt, locale)}, после ожидания (${ruPlural(days, "день", "дня", "дней")}).`
            : "Период ожидания закончился, поэтому разблокировка без вашего ПИН-кода уже открыта."),
        `Отменить её отсюда нельзя, но теперь вы в курсе и можете поговорить об этом. Запрос всё ещё можно отменить на ${k.prep}.`,
        stopLink(env, to, locale),
      );
    }
    default:
      return email(
        locale,
        "An unlock was requested",
        `An unlock was requested on ${enTheirDevice(to, platform)}. ` +
          (days > 0
            ? `It unlocks without your PIN on ${date(readyAt, locale)}, after a ${days}-day wait.`
            : "Its waiting period is over, so it can be unlocked without your PIN now."),
        `You can't stop it from here, but now you know, and you might want to talk about it. The request can still be cancelled on the ${enKind(platform)}.`,
        stopLink(env, to, locale),
      );
  }
};

export const lockRemovedEmail = (to: Recipient, platform: Platform): Email => {
  const locale = normalizeLocale(to.locale);
  if (isExtra(locale)) return extraLockRemovedEmail(locale, to, platform);
  switch (locale) {
    case "de":
      return email(
        locale,
        "Die Sperre wurde aufgehoben",
        `Die KeepTomorrow-Sperre auf ${deDeviceDat(to, platform)} wurde aufgehoben. Du erhältst keine weiteren E-Mails mehr dazu, und wir haben deine Adresse gelöscht.`,
      );
    case "da":
      return email(
        locale,
        "Låsen blev fjernet",
        `KeepTomorrow-låsen på ${daTheirDevice(to, platform)} blev fjernet. Du får ikke flere e-mails om den, og vi har slettet din adresse.`,
      );
    case "ru":
      return email(
        locale,
        "Блокировка снята",
        `Блокировка KeepTomorrow на ${ruDevicePrep(to, platform)} была снята. Вы больше не будете получать письма о ней, и мы удалили ваш адрес.`,
      );
    default:
      return email(
        locale,
        "The lock was removed",
        `The KeepTomorrow lock on ${enTheirDevice(to, platform)} was removed. You won't get more emails about it, and we've deleted your address.`,
      );
  }
};

export const checkInsStoppedEmail = (env: Env, to: Recipient, platform: Platform): Email => {
  const locale = normalizeLocale(to.locale);
  if (isExtra(locale)) return extraCheckInsStoppedEmail(locale, to, platform, extraCtx(env, locale, to.token));
  switch (locale) {
    case "de":
      return email(
        locale,
        "Lebenszeichen ausgeblieben",
        `${capFirst(deDeviceNom(to, platform))} hat sich seit etwa 2 Tagen nicht mehr bei KeepTomorrow gemeldet. Es ist vielleicht einfach ausgeschaltet oder offline, oder es wurde zurückgesetzt, wodurch die Sperre entfällt.`,
        "Vielleicht möchtest du nachfragen. Wir schreiben dir erst wieder deswegen, wenn es sich wieder meldet und dann erneut ausbleibt. Meldet es sich 90 Tage lang nicht, löschen wir den Eintrag und deine Adresse.",
        stopLink(env, to, locale),
      );
    case "da":
      return email(
        locale,
        "Tjek-ind er stoppet",
        `${capFirst(daTheirDevice(to, platform))} har ikke tjekket ind hos KeepTomorrow i omkring 2 dage. Den er måske bare slukket eller offline, eller den kan være blevet nulstillet, hvilket fjerner låsen.`,
        "Du har måske lyst til at spørge ind til det. Vi sender dig kun e-mail om dette igen, hvis den tjekker ind og derefter stopper igen. Hvis den ikke tjekker ind i 90 dage, sletter vi registreringen og din adresse.",
        stopLink(env, to, locale),
      );
    case "ru":
      return email(
        locale,
        "Проверки прекратились",
        `${capFirst(ruDeviceNom(to, platform))} не выходил на связь с KeepTomorrow около 2 дней. Возможно, устройство просто выключено или без интернета, либо его сбросили, что снимает блокировку.`,
        "Возможно, стоит уточнить, всё ли в порядке. Мы снова напишем об этом, только если устройство выйдет на связь, а потом опять пропадёт. Если оно не выйдет на связь за 90 дней, мы удалим запись и ваш адрес.",
        stopLink(env, to, locale),
      );
    default: {
      const device = enTheirDevice(to, platform);
      return email(
        locale,
        "Check-ins stopped",
        `${capFirst(device)} hasn't checked in with KeepTomorrow for about 2 days. It may just be switched off or offline, or it may have been reset, which removes the lock.`,
        "You might want to ask about it. We'll only email you about this again if it checks in and then stops again. If it doesn't check in for 90 days, we delete its record and your address.",
        stopLink(env, to, locale),
      );
    }
  }
};

export const protectionOffEmail = (env: Env, to: Recipient, platform: Platform, minutes: number): Email => {
  const locale = normalizeLocale(to.locale);
  const hours = Math.round(minutes / 60);
  if (isExtra(locale)) return extraProtectionOffEmail(locale, to, platform, hours, extraCtx(env, locale, to.token));
  switch (locale) {
    case "de":
      return email(
        locale,
        "Der Schutz war ausgeschaltet",
        `Der KeepTomorrow-Schutz auf ${deDeviceDat(to, platform)} war seit dem letzten Lebenszeichen etwa ${hours} ${hours === 1 ? "Stunde" : "Stunden"} lang aus. In dieser Zeit waren Glücksspielseiten nicht blockiert.`,
        "Er wurde möglicherweise ausgeschaltet, oder es gibt einen harmlosen Grund, wie eine andere VPN-App oder einen Energiesparmodus. Vielleicht möchtest du nachfragen.",
        stopLink(env, to, locale),
      );
    case "da":
      return email(
        locale,
        "Beskyttelsen var slået fra",
        `KeepTomorrows beskyttelse på ${daTheirDevice(to, platform)} var slået fra i omkring ${hours} ${hours === 1 ? "time" : "timer"} siden sidste tjek-ind. Spillesider var ikke blokeret i det tidsrum.`,
        "Den kan være blevet slået fra, eller der kan være en uskyldig årsag, såsom en anden VPN-app eller strømbesparelse. Du har måske lyst til at spørge ind til det.",
        stopLink(env, to, locale),
      );
    case "ru":
      return email(
        locale,
        "Защита была отключена",
        `Защита KeepTomorrow на ${ruDevicePrep(to, platform)} была выключена примерно ${ruPlural(hours, "час", "часа", "часов")} с момента последней проверки. В это время игорные сайты не блокировались.`,
        "Её могли выключить вручную, либо причина безобидна, например другое VPN-приложение или режим энергосбережения. Возможно, стоит уточнить.",
        stopLink(env, to, locale),
      );
    default: {
      const device = enTheirDevice(to, platform);
      return email(
        locale,
        "Protection was off",
        `KeepTomorrow's protection on ${device} was off for about ${hours} hours since it last checked in. Gambling sites weren't blocked during that time.`,
        "It may have been switched off, or it may have an innocent reason, like another VPN app or a battery saver. You might want to ask about it.",
        stopLink(env, to, locale),
      );
    }
  }
};

// For trusted people who confirmed before these emails existed.
export const offAlertsEmail = (env: Env, to: Recipient, platform: Platform): Email => {
  const locale = normalizeLocale(to.locale);
  if (isExtra(locale)) return extraOffAlertsEmail(locale, to, platform, extraCtx(env, locale, to.token));
  const confirmUrl = `${siteUrl(env, locale, "/confirm")}?token=${to.token}`;
  switch (locale) {
    case "de":
      return email(
        locale,
        "Neu: eine E-Mail, wenn der Schutz aus ist",
        `KeepTomorrow kann dich jetzt auch informieren, wenn der Schutz auf ${deDeviceDat(to, platform)} länger als etwa 6 Stunden aus war, zum Beispiel weil er ausgeschaltet wurde.`,
        `Wenn du diese E-Mails ebenfalls erhalten möchtest, stimme hier zu:\n${confirmUrl}`,
        "Falls nicht, musst du nichts tun. Du erhältst weiterhin nur die E-Mails, denen du vorher zugestimmt hast.",
        stopLink(env, to, locale),
      );
    case "da":
      return email(
        locale,
        "Nyt: en e-mail når beskyttelsen er slået fra",
        `KeepTomorrow kan nu også give dig besked, når beskyttelsen på ${daTheirDevice(to, platform)} har været slået fra i mere end omkring 6 timer, for eksempel fordi den blev slået fra.`,
        `Hvis du også ønsker disse e-mails, kan du give samtykke her:\n${confirmUrl}`,
        "Hvis ikke, behøver du ikke gøre noget. Du vil fortsat kun få de e-mails, du tidligere har sagt ja til.",
        stopLink(env, to, locale),
      );
    case "ru":
      return email(
        locale,
        "Новое: письмо при отключении защиты",
        `Теперь KeepTomorrow может сообщать вам, если защита на ${ruDevicePrep(to, platform)} была выключена более 6 часов, например из-за ручного отключения.`,
        `Если вы хотите получать и такие письма, подтвердите согласие здесь:\n${confirmUrl}`,
        "Если нет, ничего делать не нужно. Вы продолжите получать только те письма, на которые согласились раньше.",
        stopLink(env, to, locale),
      );
    default:
      return email(
        locale,
        "New: an email when protection is off",
        `KeepTomorrow can now also tell you when protection on ${enTheirDevice(to, platform)} was off for more than about 6 hours, for example because it was switched off.`,
        `If you'd like these emails too, agree here:\n${confirmUrl}`,
        "If not, there's nothing to do. You'll keep getting only the emails you agreed to before.",
        stopLink(env, to, locale),
      );
  }
};
