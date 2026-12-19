import type { Env } from "./env";

/** A trusted person, as the emails need them. `name` is the user's first name, if they chose one. */
export interface Recipient {
  email: string;
  name: string | null;
  token: string;
}

export type Platform = "android" | "windows" | "ios" | "macos";

interface Email {
  subject: string;
  text: string;
}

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

const email = (subject: string, ...paragraphs: string[]): Email => ({
  subject,
  text: ["Hi,", ...paragraphs, "KeepTomorrow"].join("\n\n"),
});

const kind = (platform: Platform) =>
  platform === "android" ? "phone" : platform === "ios" ? "iPhone or iPad" : platform === "macos" ? "Mac" : "computer";

/** "Alex's phone", or "the phone you're the trusted person for" without a name. */
const theirDevice = (to: Recipient, platform: Platform) =>
  to.name ? `${to.name}'s ${kind(platform)}` : `the ${kind(platform)} you're the trusted person for`;

const stopLink = (env: Env, to: Recipient) => `To stop these emails: ${env.SITE_URL}/stop?token=${to.token}`;

const date = (ms: number) =>
  new Date(ms).toLocaleDateString("en-GB", { day: "numeric", month: "long", year: "numeric", timeZone: "UTC" });

// Anyone can type in an address, so this one carries no name or other text from the app.
export const confirmEmail = (env: Env, token: string, platform: Platform) =>
  email(
    "Someone asked you to be their trusted person",
    `Someone is setting up KeepTomorrow, a self-exclusion tool that blocks gambling sites on their ${kind(platform)}, and asked you to be their trusted person.`,
    `If you agree, we'll email you only about the lock: when an unlock is requested, when the lock is removed, when their ${kind(platform)} stops checking in, and when its protection was off for hours. Never about what they browse.`,
    `To agree, open this link:\n${env.SITE_URL}/confirm?token=${token}`,
    "For their privacy, this email doesn't say who they are. Not expecting it? Just ignore it, and we'll delete your address within 7 days.",
  );

export const unlockRequestedEmail = (env: Env, to: Recipient, platform: Platform, days: number, readyAt: number) =>
  email(
    "An unlock was requested",
    `An unlock was requested on ${theirDevice(to, platform)}. ` +
      (days > 0
        ? `It unlocks without your PIN on ${date(readyAt)}, after a ${days}-day wait.`
        : "Its waiting period is over, so it can be unlocked without your PIN now."),
    `You can't stop it from here, but now you know, and you might want to talk about it. The request can still be cancelled on the ${kind(platform)}.`,
    stopLink(env, to),
  );

export const lockRemovedEmail = (to: Recipient, platform: Platform) =>
  email(
    "The lock was removed",
    `The KeepTomorrow lock on ${theirDevice(to, platform)} was removed. You won't get more emails about it, and we've deleted your address.`,
  );

export const checkInsStoppedEmail = (env: Env, to: Recipient, platform: Platform) => {
  const device = theirDevice(to, platform);
  return email(
    "Check-ins stopped",
    `${device[0].toUpperCase() + device.slice(1)} hasn't checked in with KeepTomorrow for about 2 days. It may just be switched off or offline, or it may have been reset, which removes the lock.`,
    "You might want to ask about it. We'll only email you about this again if it checks in and then stops again. If it doesn't check in for 90 days, we delete its record and your address.",
    stopLink(env, to),
  );
};

export const protectionOffEmail = (env: Env, to: Recipient, platform: Platform, minutes: number) => {
  const device = theirDevice(to, platform);
  return email(
    "Protection was off",
    `KeepTomorrow's protection on ${device} was off for about ${Math.round(minutes / 60)} hours since it last checked in. Gambling sites weren't blocked during that time.`,
    "It may have been switched off, or it may have an innocent reason, like another VPN app or a battery saver. You might want to ask about it.",
    stopLink(env, to),
  );
};

// For trusted people who confirmed before these emails existed.
export const offAlertsEmail = (env: Env, to: Recipient, platform: Platform) =>
  email(
    "New: an email when protection is off",
    `KeepTomorrow can now also tell you when protection on ${theirDevice(to, platform)} was off for more than about 6 hours, for example because it was switched off.`,
    `If you'd like these emails too, agree here:\n${env.SITE_URL}/confirm?token=${to.token}`,
    "If not, there's nothing to do. You'll keep getting only the emails you agreed to before.",
    stopLink(env, to),
  );
