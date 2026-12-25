import type { Device } from "./devices";
import { confirmEmail, normalizeLocale, send, unlockRequestedEmail, type Locale, type Recipient } from "./email";
import type { Env } from "./env";
import { DAY, HttpError, ok, randomToken, type Body } from "./http";

// Confirm emails, so the endpoint can't be used to spam someone: per device and per mailbox in 24 hours,
// and in all per day, which keeps most of the email quota (100 a day on Resend's free plan) for the alerts.
const PER_DEVICE = 5;
const PER_ADDRESS = 3;
const PER_DAY = 50;

const EMAIL = /^[^\s@<>()[\],;:"]+@[a-z0-9-]+(\.[a-z0-9-]+)+$/;
const NAME = /^[\p{L}\p{M}'’ -]{1,40}$/u;
const TOKEN = /^[0-9a-f]{64}$/;

/** What the trusted person agrees to on the /confirm page (per language), stored with their confirmation. */
export const CONSENT_BY_LOCALE: Record<Locale, string> = {
  en:
    "I agree that KeepTomorrow keeps my email address and sends me emails about this lock: when they ask " +
    "for an unlock without my PIN, when the lock is removed, when their device stops checking in for about " +
    "48 hours, and when its protection was off for more than about 6 hours. I can stop them at any time.",
  de:
    "Ich stimme zu, dass KeepTomorrow meine E-Mail-Adresse speichert und mir E-Mails über diese Sperre sendet: " +
    "wenn ohne meine PIN eine Entsperrung angefordert wird, wenn die Sperre aufgehoben wird, wenn sich das Gerät " +
    "etwa 48 Stunden lang nicht meldet und wenn der Schutz länger als etwa 6 Stunden aus war. Ich kann sie jederzeit abbestellen.",
  da:
    "Jeg giver samtykke til, at KeepTomorrow gemmer min e-mailadresse og sender mig e-mails om denne lås: " +
    "når der anmodes om oplåsning uden min PIN-kode, når låsen fjernes, når enheden holder op med at tjekke ind " +
    "i omkring 48 timer, og når beskyttelsen har været slået fra i mere end omkring 6 timer. Jeg kan stoppe dem når som helst.",
  es:
    "Acepto que KeepTomorrow guarde mi dirección de correo electrónico y me envíe correos sobre este bloqueo: " +
    "cuando se solicite un desbloqueo sin mi PIN, cuando se retire el bloqueo, cuando su dispositivo deje de " +
    "reportarse durante unas 48 horas y cuando su protección haya estado desactivada durante más de unas 6 horas. " +
    "Puedo detener estos correos en cualquier momento.",
  fr:
    "J’accepte que KeepTomorrow conserve mon adresse e-mail et m’envoie des e-mails au sujet de ce verrou : " +
    "lorsque cette personne demande un déverrouillage sans mon code PIN, lorsque le verrou est retiré, lorsque son " +
    "appareil cesse de se signaler pendant environ 48 heures et lorsque sa protection a été désactivée pendant plus " +
    "d’environ 6 heures. Je peux les arrêter à tout moment.",
  it:
    "Accetto che KeepTomorrow conservi il mio indirizzo email e mi invii email relative a questo blocco: quando " +
    "viene richiesto uno sblocco senza il mio PIN, quando il blocco viene rimosso, quando il suo dispositivo smette " +
    "di inviare verifiche per circa 48 ore e quando la sua protezione è rimasta disattivata per più di circa 6 ore. " +
    "Posso interromperle in qualsiasi momento.",
  pt:
    "Concordo que o KeepTomorrow guarde meu endereço de e-mail e me envie e-mails sobre este bloqueio: quando " +
    "solicitarem o desbloqueio sem o meu PIN, quando o bloqueio for removido, quando o dispositivo ficar cerca de " +
    "48 horas sem enviar sinal de atividade e quando a proteção ficar desativada por mais de cerca de 6 horas. " +
    "Posso interromper esses e-mails a qualquer momento.",
  nl:
    "Ik ga ermee akkoord dat KeepTomorrow mijn e-mailadres bewaart en mij e-mails stuurt over deze vergrendeling: " +
    "wanneer zonder mijn PIN om ontgrendeling wordt gevraagd, wanneer de vergrendeling wordt verwijderd, wanneer " +
    "het apparaat ongeveer 48 uur lang geen check-in stuurt en wanneer de bescherming langer dan ongeveer 6 uur " +
    "uit stond. Ik kan deze e-mails op elk moment stopzetten.",
  sv:
    "Jag samtycker till att KeepTomorrow sparar min e-postadress och skickar mejl till mig om det här låset: " +
    "när upplåsning begärs utan min PIN-kod, när låset tas bort, när enheten slutar checka in i ungefär 48 timmar " +
    "och när skyddet har varit avstängt i mer än ungefär 6 timmar. Jag kan stoppa dem när som helst.",
  nb:
    "Jeg samtykker til at KeepTomorrow lagrer e-postadressen min og sender meg e-poster om denne låsen: når " +
    "personen ber om opplåsing uten min PIN-kode, når låsen fjernes, når enheten ikke har sjekket inn på omtrent " +
    "48 timer, og når beskyttelsen har vært slått av i mer enn omtrent 6 timer. Jeg kan stoppe e-postene når som helst.",
  fi:
    "Hyväksyn, että KeepTomorrow säilyttää sähköpostiosoitteeni ja lähettää minulle sähköposteja tästä lukituksesta: " +
    "kun hän pyytää lukituksen poistoa ilman PIN-koodiani, kun lukitus poistetaan, kun hänen laitteensa ei ole ottanut " +
    "yhteyttä noin 48 tuntiin ja kun sen suojaus on ollut pois päältä yli noin 6 tuntia. Voin lopettaa viestit milloin tahansa.",
  pl:
    "Wyrażam zgodę na przechowywanie mojego adresu e-mail przez KeepTomorrow oraz wysyłanie mi wiadomości dotyczących " +
    "tej blokady: gdy zostanie zgłoszona prośba o odblokowanie bez mojego kodu PIN, gdy blokada zostanie usunięta, " +
    "gdy urządzenie nie wysyła zgłoszeń statusu przez około 48 godzin oraz gdy jego ochrona była wyłączona przez ponad " +
    "około 6 godzin. Mogę zrezygnować z tych wiadomości w dowolnym momencie.",
  cs:
    "Souhlasím s tím, aby KeepTomorrow uchovával mou e-mailovou adresu a posílal mi e-maily k tomuto zámku: když " +
    "dotyčná osoba požádá o odemknutí bez mého kódu PIN, když bude zámek odstraněn, když se její zařízení přibližně " +
    "48 hodin neohlásí a když bude jeho ochrana vypnutá déle než přibližně 6 hodin. E-maily mohu kdykoli zastavit.",
  tr:
    "KeepTomorrow'un e-posta adresimi saklamasını ve bu kilitle ilgili olarak şu durumlarda bana e-posta göndermesini " +
    "kabul ediyorum: PIN'im olmadan kilit açma talebinde bulunulduğunda, kilit kaldırıldığında, cihazı yaklaşık 48 saat " +
    "boyunca durum bildirimi göndermediğinde ve koruması yaklaşık 6 saatten uzun süre kapalı kaldığında. Bu e-postaları " +
    "istediğim zaman durdurabilirim.",
  ru:
    "Я соглашаюсь с тем, что KeepTomorrow хранит мой адрес электронной почты и отправляет мне письма об этой блокировке: " +
    "при запросе разблокировки без моего ПИН-кода, при снятии блокировки, если устройство не выходит на связь около 48 часов " +
    "и если защита была отключена более 6 часов. Я могу отказаться от них в любой момент.",
  uk:
    "Я погоджуюся з тим, що KeepTomorrow зберігає мою електронну адресу та надсилає мені листи про це блокування: " +
    "коли запитують розблокування без мого PIN-коду, коли блокування знімають, коли пристрій не виходить на зв’язок " +
    "близько 48 годин і коли захист на ньому був вимкнений довше ніж приблизно 6 годин. Я можу зупинити ці листи в будь-який момент.",
};

export const CONSENT = CONSENT_BY_LOCALE.en;

/** The mailbox an address reaches: without a +tag, and for Gmail without dots. */
export function mailbox(email: string) {
  const [local, domain] = email.split("@");
  const name = local.split("+")[0];
  return domain === "gmail.com" || domain === "googlemail.com" ? `${name.replaceAll(".", "")}@gmail.com` : `${name}@${domain}`;
}

/**
 * PUT /api/devices/:id/trusted: {"email", "name"?, "locale"?}. Replaces the trusted person and emails them a confirm link,
 * or only changes the name/locale if this address already confirmed.
 */
export async function setTrusted(env: Env, device: Device, body: Body) {
  if (device.mode !== "trusted") throw new HttpError(409, "this lock has no trusted person");
  const email = typeof body.email === "string" ? body.email.trim().toLowerCase() : "";
  if (email.length > 254 || !EMAIL.test(email)) throw new HttpError(400, "invalid email");
  const name = body.name == null ? null : String(body.name).trim() || null;
  if (name !== null && !NAME.test(name)) throw new HttpError(400, "invalid name");
  const locale = normalizeLocale(body.locale);

  const current = await env.DB.prepare("SELECT email, confirmed_at FROM trusted_people WHERE device_id = ? AND active = 1")
    .bind(device.id)
    .first<{ email: string; confirmed_at: number | null }>();
  if (current?.email === email && current.confirmed_at !== null) {
    // Asking again never undoes a confirmation.
    if (body.locale !== undefined) {
      await env.DB.prepare("UPDATE trusted_people SET name = ?, locale = ? WHERE device_id = ? AND active = 1")
        .bind(name, locale, device.id)
        .run();
    } else {
      await env.DB.prepare("UPDATE trusted_people SET name = ? WHERE device_id = ? AND active = 1").bind(name, device.id).run();
    }
    return ok();
  }
  // Someone new: the old person gets no more emails, even if this confirm email can't go out.
  if (current && current.email !== email) await env.DB.batch(endTrusted(env, device.id));

  const box = mailbox(email);
  const now = Date.now();
  const today = Math.floor(now / DAY);
  const sent = await env.DB.prepare(
    `SELECT total(device_id = ?1) AS device, total(mailbox = ?2) AS address,
       coalesce((SELECT count FROM confirm_emails WHERE day = ?4), 0) AS today
     FROM trusted_people WHERE created_at > ?3 AND (device_id = ?1 OR mailbox = ?2)`,
  )
    .bind(device.id, box, now - DAY, today)
    .first<{ device: number; address: number; today: number }>();
  if (sent!.device >= PER_DEVICE || sent!.address >= PER_ADDRESS || sent!.today >= PER_DAY) {
    throw new HttpError(429, "too many confirm emails, try again tomorrow");
  }

  const token = randomToken();
  if (!(await send(env, email, confirmEmail(env, token, device.platform, locale)))) throw new HttpError(502, "email not sent");
  await env.DB.batch([
    ...endTrusted(env, device.id),
    env.DB.prepare(
      "INSERT INTO trusted_people (device_id, email, mailbox, name, token, created_at, locale) VALUES (?, ?, ?, ?, ?, ?, ?)",
    ).bind(device.id, email, box, name, token, now, locale),
    env.DB.prepare("INSERT INTO confirm_emails (day, count) VALUES (?, 1) ON CONFLICT (day) DO UPDATE SET count = count + 1")
      .bind(today),
  ]);
  return ok();
}

/**
 * Ends the trusted person of the devices whose ids `devices` (SQL) selects. A confirmed one is deleted;
 * unconfirmed rows stay, inactive and without the name, until the 7-day cleanup, so the limits above hold.
 */
export const endTrustedOf = (env: Env, devices: string, ...params: unknown[]) => [
  env.DB.prepare(`DELETE FROM trusted_people WHERE confirmed_at IS NOT NULL AND device_id IN (${devices})`).bind(...params),
  env.DB.prepare(`UPDATE trusted_people SET active = 0, name = NULL WHERE device_id IN (${devices})`).bind(...params),
];

export const endTrusted = (env: Env, deviceId: string) => endTrustedOf(env, "?", deviceId);

/** The device's trusted person, if they confirmed. Only they get emails about the lock. */
export const confirmedTrusted = (env: Env, deviceId: string) =>
  env.DB.prepare(
    "SELECT email, name, token, locale FROM trusted_people WHERE device_id = ? AND active = 1 AND confirmed_at IS NOT NULL",
  )
    .bind(deviceId)
    .first<Recipient>();

function linkToken(body: Body) {
  if (typeof body.token !== "string" || !TOKEN.test(body.token)) throw new HttpError(400, "invalid token");
  return body.token;
}

/** POST /api/trusted/confirm: {"token", "locale"?}, sent by the /confirm page after the person ticks their consent. */
export async function confirm(env: Env, body: Body) {
  const link = linkToken(body);
  const person = await env.DB.prepare(
    `SELECT t.email, t.name, t.token, t.locale, t.confirmed_at, t.off_alerts, d.platform, d.unlock_ready_at
     FROM trusted_people t JOIN devices d ON d.id = t.device_id WHERE t.token = ? AND t.active = 1`,
  )
    .bind(link)
    .first<Recipient & Pick<Device, "platform" | "unlock_ready_at"> & { confirmed_at: number | null; off_alerts: number }>();
  if (!person) throw new HttpError(404, "link not valid");

  // Store the exact consent words from the page language the trusted person read and ticked.
  const locale = body.locale !== undefined ? normalizeLocale(body.locale) : normalizeLocale(person.locale);
  const consent = CONSENT_BY_LOCALE[locale];

  if (person.confirmed_at !== null) {
    // Confirmed before "protection was off" emails existed: agreeing to the new words adds them.
    if (!person.off_alerts) {
      await env.DB.prepare("UPDATE trusted_people SET consent = ?, locale = ?, off_alerts = 1 WHERE token = ?")
        .bind(consent, locale, link)
        .run();
    }
    return ok();
  }

  const now = Date.now();
  const first = await env.DB.prepare(
    "UPDATE trusted_people SET confirmed_at = ?, consent = ?, locale = ?, off_alerts = 1 WHERE token = ? AND active = 1 AND confirmed_at IS NULL",
  )
    .bind(now, consent, locale, link)
    .run();
  // An unlock requested before they confirmed was emailed to no one, so they hear about it now.
  const readyAt = person.unlock_ready_at;
  if (first.meta.changes && readyAt !== null) {
    const days = Math.max(0, Math.ceil((readyAt - now) / DAY));
    if (!(await send(env, person.email, unlockRequestedEmail(env, { ...person, locale }, person.platform, days, readyAt)))) {
      await env.DB.prepare("UPDATE trusted_people SET confirmed_at = NULL, consent = NULL, off_alerts = 0 WHERE token = ?")
        .bind(link)
        .run();
      throw new HttpError(502, "email not sent");
    }
  }
  return ok();
}

/** POST /api/trusted/stop: {"token"}, sent by the /stop page. Deletes the address, so no more emails. */
export async function stop(env: Env, body: Body) {
  const result = await env.DB.prepare("DELETE FROM trusted_people WHERE token = ?").bind(linkToken(body)).run();
  if (!result.meta.changes) throw new HttpError(404, "link not valid");
  return ok();
}
