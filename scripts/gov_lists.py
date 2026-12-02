#!/usr/bin/env python3
"""Downloads government blocklists of illegal gambling sites and writes one domain per line into
the app's assets (gov-<country>.txt). If a source fails or suddenly shrinks, its previous file is
kept. clean_lists.py removes anything unsafe afterwards."""
import io
import re
import sys
import urllib.request
import zipfile
from pathlib import Path

OUT = Path(__file__).resolve().parent.parent / "android/app/src/main/assets/blocklist"
VALID = re.compile(r"^(?:[a-z0-9_-]+\.)+(?:[a-z]{2,63}|xn--[a-z0-9-]+)$")


def fetch(url: str) -> bytes:
    request = urllib.request.Request(url, headers={"User-Agent": "KeepTomorrow list updater"})
    with urllib.request.urlopen(request, timeout=120) as response:
        return response.read()


def clean(entry: str) -> str | None:
    """A bare domain from a list entry or URL, or None if it isn't a domain."""
    host = re.sub(r"^[a-z]+://", "", entry.strip().lower())
    host = host.split("/")[0].split(":")[0].strip(".").removeprefix("www.")
    try:
        host = host.encode("idna").decode("ascii")
    except UnicodeError:
        return None
    return host if VALID.match(host) else None


def poland() -> list[str]:
    xml = fetch("https://hazard.mf.gov.pl/api/Register").decode("utf-8")
    return re.findall(r"<AdresDomeny>([^<]+)</AdresDomeny>", xml)


def italy() -> list[str]:
    page = fetch("https://www.adm.gov.it/portale/en/siti-web-inibiti-giochi").decode("utf-8", "replace")
    path = re.search(r'/portale/documents/[^"]+elenco_siti_inibiti_giochi\.txt[^"]*', page).group(0)
    return fetch("https://www.adm.gov.it" + path.replace("&amp;", "&")).decode("utf-8", "replace").splitlines()


def switzerland() -> list[str]:
    text = fetch("https://blocklist.gespa.ch/gespa_blocklist.txt").decode("utf-8", "replace")
    return [line for line in text.splitlines() if not line.startswith("#")]


def romania() -> list[str]:
    # The regulator's site (onjn.gov.ro) refuses automated downloads; this mirror tracks it.
    url = "https://raw.githubusercontent.com/null-p4n/onjn-adblock-list/main/onjn_domains.txt"
    return fetch(url).decode("utf-8", "replace").splitlines()


def greece() -> list[str]:
    workbook = zipfile.ZipFile(io.BytesIO(fetch("https://hgc.gov.gr/wp-content/uploads/blacklist.xlsx")))
    cells = []
    for name in workbook.namelist():
        if name == "xl/sharedStrings.xml" or name.startswith("xl/worksheets/sheet"):
            cells += re.findall(r"<t[^>]*>([^<]*)</t>", workbook.read(name).decode("utf-8"))
    return cells


SOURCES = {"pl": poland, "it": italy, "ch": switzerland, "ro": romania, "gr": greece}


def main() -> None:
    OUT.mkdir(parents=True, exist_ok=True)
    for code, source in SOURCES.items():
        target = OUT / f"gov-{code}.txt"
        try:
            domains = sorted({d for d in map(clean, source()) if d})
        except Exception as error:  # One broken source shouldn't stop the others.
            print(f"gov-{code}: failed ({error}), keeping the previous file", file=sys.stderr)
            continue
        previous = len(target.read_text().splitlines()) if target.exists() else 0
        if len(domains) < previous // 2:  # Likely an error page, not a real list.
            print(f"gov-{code}: only {len(domains)} domains (was {previous}), keeping the previous file", file=sys.stderr)
            continue
        target.write_text("\n".join(domains) + "\n")
        print(f"gov-{code}: {len(domains)} domains")


if __name__ == "__main__":
    main()
