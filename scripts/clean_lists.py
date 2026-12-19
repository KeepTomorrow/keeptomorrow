#!/usr/bin/env python3
"""Last check before lists go into the app: drops any entry that would block a big platform or
a whole country suffix. The app also blocks every subdomain of an entry, so an entry like
'google.com' would take down Gmail and the Play Store. Runs over every list file in the folder it's
given, which is laid out like the app's assets."""
import sys
from pathlib import Path

# Big platforms: never block these or a parent domain (subdomains like a hosted spam site may still be listed).
PROTECTED = {
    "google.com", "play.google.com", "googleapis.com", "gstatic.com", "android.com", "gmail.com",
    "youtube.com", "apple.com", "icloud.com", "microsoft.com", "live.com", "outlook.com",
    "office.com", "windows.com", "facebook.com", "instagram.com", "whatsapp.com", "whatsapp.net",
    "messenger.com", "x.com", "twitter.com", "reddit.com", "discord.com", "discord.gg", "twitch.tv",
    "steampowered.com", "steamcommunity.com", "valvesoftware.com", "amazon.com", "amazonaws.com",
    "cloudfront.net", "akamai.net", "akamaized.net", "cloudflare.com", "wikipedia.org",
    "github.com", "github.io", "githubusercontent.com", "paypal.com", "stripe.com", "spotify.com",
    "netflix.com", "tiktok.com", "telegram.org", "t.me", "signal.org", "zoom.us", "samsung.com",
    "blogspot.com", "wordpress.com", "medium.com", "tumblr.com", "wixsite.com", "netlify.app",
    "vercel.app", "pages.dev", "web.app", "firebaseapp.com", "herokuapp.com", "azurewebsites.net",
    "bit.ly", "tinyurl.com", "linktr.ee", "sites.google.com", "keeptomorrow.app",
}
# Licensed retail banks, neobanks and everyday payment services: never block root or any subdomain.
PROTECTED_BANKS = {
    "traderepublic.com", "revolut.com", "n26.com", "wise.com", "bunq.com", "monzo.com",
    "starlingbank.com", "klarna.com", "c24.de", "dkb.de", "ing.de", "ing.nl", "ing.com",
    "comdirect.de", "consorsbank.de", "sparkasse.de", "deutsche-bank.de", "commerzbank.de",
    "postbank.de", "volksbank.de", "vr.de", "hypovereinsbank.de", "targobank.de", "norisbank.de",
    "ubs.com", "postfinance.ch", "raiffeisen.ch", "swissquote.com", "saxobank.com", "home.saxo",
    "barclays.co.uk", "barclays.com", "hsbc.com", "hsbc.co.uk", "lloydsbank.com", "halifax.co.uk",
    "bankofscotland.co.uk", "natwest.com", "rbs.co.uk", "nationwide.co.uk",
    "santander.co.uk", "santander.com", "santander.de", "rabobank.nl", "abnamro.nl", "digid.nl",
    "nordea.com", "danskebank.com", "jyskebank.dk", "sydbank.dk", "lunar.app",
    "mitid.dk", "mobilepay.dk", "mobilepay.fi", "bankid.com", "bankid.no", "swish.nu", "vipps.no",
    "ausweisapp.bund.de",
    "bnpparibas.com", "societegenerale.com", "credit-agricole.fr", "unicredit.eu",
    "intesasanpaolo.com", "chase.com", "jpmorgan.com", "bankofamerica.com", "wellsfargo.com",
    "citi.com", "citibank.com", "capitalone.com", "usbank.com", "pnc.com", "td.com", "tdbank.com",
    "rbc.com", "scotiabank.com", "bmo.com", "cibc.com",
    "commbank.com.au", "anz.com.au", "westpac.com.au", "nab.com.au",
    "schwab.com", "fidelity.com", "vanguard.com", "sofi.com", "ally.com", "discover.com",
    "americanexpress.com", "visa.com", "mastercard.com", "cash.app", "venmo.com",
}
SECOND_LEVEL = {"co", "com", "net", "org", "gov", "ac", "edu", "gob", "or", "ne", "go"}


def unsafe(entry: str) -> bool:
    labels = entry.split(".")
    if len(labels) < 2:
        return True
    if len(labels) == 2 and labels[0] in SECOND_LEVEL and len(labels[1]) == 2:
        return True  # A whole country suffix like co.uk
    if any(site == entry or site.endswith("." + entry) for site in PROTECTED):
        return True
    return any(bank == entry or entry.endswith("." + bank) or bank.endswith("." + entry) for bank in PROTECTED_BANKS)


def clean(path: Path) -> int:
    lines = path.read_text(encoding="utf-8").splitlines()
    kept = [line for line in lines if line.startswith("#") or not line.strip() or not unsafe(line.strip().lower())]
    if len(kept) != len(lines):
        path.write_text("\n".join(kept) + "\n", encoding="utf-8")
    return len(lines) - len(kept)


def main(folder: Path) -> None:
    for path in sorted(folder.glob("*/*.txt")):
        if path.parent.name == "licenses":
            continue
        removed = clean(path)
        if removed:
            print(f"{path.name}: removed {removed} unsafe entries", file=sys.stderr)


if __name__ == "__main__":
    main(Path(sys.argv[1]))
