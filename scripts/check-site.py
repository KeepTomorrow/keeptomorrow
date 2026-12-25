"""Serves website/ locally and checks every page across all locales: links, fragments, hreflang,
assets, well-formed HTML, forbidden medical wording per language, em dashes, and consent text.

Usage: python3 scripts/check-site.py
"""
import json
import re
import sys
import threading
import urllib.error
import urllib.request
from functools import partial
from html.parser import HTMLParser
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import urljoin, urlparse

ROOT = Path(__file__).resolve().parent.parent
SITE = ROOT / "website"
SERVER = ROOT / "server" / "src" / "trusted.ts"
LOCALES_FILE = SITE / "i18n" / "locales.json"


class Quiet(SimpleHTTPRequestHandler):
    def log_message(self, *args):
        pass


httpd = ThreadingHTTPServer(("127.0.0.1", 0), partial(Quiet, directory=str(SITE)))
threading.Thread(target=httpd.serve_forever, daemon=True).start()
BASE = f"http://127.0.0.1:{httpd.server_port}/"
VOID = {"area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "source", "track", "wbr"}
SVG_SELF_CLOSING_OK = {"path", "circle", "rect", "line", "polyline", "polygon", "use", "stop", "ellipse"}
EXPECTED_MISSING = {"/download", "/download/windows", "/download/phone-setup"}  # Served by the Worker.
DEFAULT_FORBIDDEN = re.compile(r"\b(treatment|therapy|therapeutic|relapse prevention|cure|guarantee[sd]? (it|that))\b", re.I)

locale_cfg = json.loads(LOCALES_FILE.read_text(encoding="utf-8")) if LOCALES_FILE.exists() else None
FORBIDDEN_BY_LANG = {"en": DEFAULT_FORBIDDEN}
EXPECTED_HREFLANGS: set[str] = set()
LOCALIZED_PAGE_NAMES: set[str] = set()
if locale_cfg:
    LOCALIZED_PAGE_NAMES = set(locale_cfg["pages"])
    EXPECTED_HREFLANGS = {loc["code"] for loc in locale_cfg["locales"]} | {"x-default"}
    for loc in locale_cfg["locales"]:
        if loc.get("forbidden"):
            FORBIDDEN_BY_LANG[loc["code"]] = re.compile(loc["forbidden"], re.I | re.U)

problems = []


class Page(HTMLParser):
    def __init__(self):
        super().__init__(convert_charrefs=True)
        self.stack, self.ids, self.links, self.h1 = [], [], [], 0
        self.title = self.lang = None
        self.in_title = False
        self.in_script = False
        self.visible_chunks: list[str] = []
        self.inline = []
        self.ldjson = None
        self.cur_label = self.consent = None
        self.hreflangs: set[str] = set()

    def handle_starttag(self, tag, attrs):
        names = [a for a, _ in attrs]
        if len(names) != len(set(names)):
            problems.append(f"{self.url}: duplicate attribute on <{tag}>")
        a = dict(attrs)
        if tag == "html":
            self.lang = a.get("lang")
        if tag == "link" and a.get("rel") == "alternate" and a.get("hreflang"):
            self.hreflangs.add(a["hreflang"])
        if tag == "h1":
            self.h1 += 1
        if tag == "title":
            self.in_title = True
        if tag in ("script", "style"):
            self.in_script = True
        if "id" in a:
            self.ids.append(a["id"])
        if "style" in a or tag == "style":
            self.inline.append(f"style on <{tag}>")
        if any(n.startswith("on") for n in names):
            self.inline.append(f"handler on <{tag}>")
        if tag == "script" and "src" not in a:
            if a.get("type") == "application/ld+json":
                self.ldjson = []
            else:
                self.inline.append("inline script")
        for attr in ("href", "src"):
            if a.get(attr):
                self.links.append(a[attr])
        if tag == "label" and "consent" in (a.get("class") or ""):
            self.cur_label = []
        if tag not in VOID:
            self.stack.append((tag, self.getpos()))

    def handle_startendtag(self, tag, attrs):
        if tag not in VOID and tag not in SVG_SELF_CLOSING_OK:
            problems.append(f"{self.url}: self-closing <{tag}/> at {self.getpos()}")
        self.handle_starttag(tag, attrs)
        if tag not in VOID:
            self.handle_endtag(tag)

    def handle_endtag(self, tag):
        if tag == "title":
            self.in_title = False
        if tag in ("script", "style"):
            self.in_script = False
        if tag == "script" and self.ldjson is not None:
            try:
                json.loads("".join(self.ldjson))
            except json.JSONDecodeError as e:
                problems.append(f"{self.url}: invalid JSON-LD ({e})")
            self.ldjson = None
        if tag == "label" and self.cur_label is not None:
            self.consent = " ".join("".join(self.cur_label).split())
            self.cur_label = None
        if tag in VOID:
            problems.append(f"{self.url}: end tag for void <{tag}>")
            return
        if not self.stack or self.stack[-1][0] != tag:
            problems.append(f"{self.url}: unbalanced </{tag}> at {self.getpos()}, open: {self.stack[-1:]}")
            for i in range(len(self.stack) - 1, -1, -1):
                if self.stack[i][0] == tag:
                    del self.stack[i:]
                    break
            return
        self.stack.pop()

    def handle_data(self, data):
        if not self.in_script:
            self.visible_chunks.append(data)
        if self.in_title:
            self.title = (self.title or "") + data
        if self.ldjson is not None:
            self.ldjson.append(data)
        if self.cur_label is not None:
            self.cur_label.append(data)


def fetch(url):
    try:
        with urllib.request.urlopen(url) as r:
            return r.status, r.read()
    except urllib.error.HTTPError as e:
        return e.code, b""


def local(path):
    """Like Cloudflare's html_handling: /confirm serves confirm.html, /de/ serves de/index.html."""
    if path.endswith("/"):
        return path + "index.html"
    if "." not in path.rsplit("/", 1)[-1]:
        candidate_dir = SITE / path.lstrip("/") / "index.html"
        if candidate_dir.exists():
            return path + "/index.html"
        return path + ".html"
    return path


pages = sorted(p.relative_to(SITE).as_posix() for p in SITE.rglob("*.html"))
parsed, fragments, assets, checked_paths = {}, [], set(), {}
for name in pages:
    raw = (SITE / name).read_bytes()
    if b"\r\n" in raw:
        problems.append(f"{name}: CRLF line endings")
    status, body = fetch(urljoin(BASE, name))
    checked_paths["/" + name] = status
    if status != 200:
        problems.append(f"{name}: HTTP {status}")
        continue
    text = body.decode("utf-8")
    if not text.lower().startswith("<!doctype html>"):
        problems.append(f"{name}: no doctype")
    p = Page()
    p.url = name
    p.feed(text)
    p.close()
    if p.stack:
        problems.append(f"{name}: unclosed {p.stack}")
    if not p.lang or not (p.title or "").strip() or p.h1 != 1:
        problems.append(f"{name}: lang={p.lang} title={p.title!r} h1={p.h1}")
    if "/" in name:
        expected_lang = name.split("/", 1)[0]
        if p.lang != expected_lang:
            problems.append(f"{name}: html lang={p.lang!r} does not match folder {expected_lang!r}")
    if len(p.ids) != len(set(p.ids)):
        problems.append(f"{name}: duplicate ids")
    if p.inline:
        problems.append(f"{name}: {p.inline}")
    if EXPECTED_HREFLANGS and Path(name).name in LOCALIZED_PAGE_NAMES:
        missing_hl = EXPECTED_HREFLANGS - p.hreflangs
        if missing_hl:
            problems.append(f"{name}: missing hreflang alternates {sorted(missing_hl)}")
    visible = " ".join(p.visible_chunks)
    forbidden_re = FORBIDDEN_BY_LANG.get(p.lang or "en", DEFAULT_FORBIDDEN)
    if forbidden := forbidden_re.search(visible):
        problems.append(f"{name}: forbidden word {forbidden.group(0)!r}")
    if "\u2014" in text:
        problems.append(f"{name}: contains em dash")
    parsed[name] = p
    for link in p.links:
        u = urlparse(urljoin(BASE + name, link))
        if u.scheme in ("mailto", "tel"):
            continue
        if u.netloc != urlparse(BASE).netloc:
            if u.scheme != "https":
                problems.append(f"{name}: non-https external {link}")
            continue
        path = local(u.path)
        assets.add(u.path)
        if u.fragment:
            fragments.append((name, path.lstrip("/"), u.fragment))
        if u.path in EXPECTED_MISSING:
            continue
        st = checked_paths.get(path)
        if st is None:
            st, _ = fetch(urljoin(BASE, path))
            checked_paths[path] = st
        if st != 200:
            problems.append(f"{name}: {link} -> HTTP {st}")

for src, target, frag in fragments:
    if target in parsed and frag not in parsed[target].ids:
        problems.append(f"{src}: #{frag} missing in {target}")

# The consent the trusted person ticks must be the exact text the server stores for every language.
trusted_src = SERVER.read_text(encoding="utf-8")
consent_block = re.search(r"CONSENT_BY_LOCALE\s*:\s*Record<Locale,\s*string>\s*=\s*\{(.*?)\n\};", trusted_src, re.S)
if not consent_block:
    problems.append("server/src/trusted.ts: CONSENT_BY_LOCALE not found")
else:
    stored_by_locale = {}
    for m in re.finditer(r'\b([a-z]{2})\s*:\s*("[^"]*"(?:\s*\+\s*"[^"]*")*)\s*,', consent_block.group(1)):
        stored_by_locale[m.group(1)] = "".join(re.findall(r'"([^"]*)"', m.group(2)))
    for code, stored in sorted(stored_by_locale.items()):
        confirm_page = "confirm.html" if code == "en" else f"{code}/confirm.html"
        if confirm_page not in parsed:
            problems.append(f"{confirm_page}: missing localized confirm page for server locale {code!r}")
            continue
        shown = parsed[confirm_page].consent
        if shown != stored:
            problems.append(f"{confirm_page} consent differs from server CONSENT_BY_LOCALE[{code!r}]:\n  shown:  {shown}\n  stored: {stored}")

print(f"pages: {len(parsed)}, internal paths: {len(assets)}, fragments: {len(fragments)}")
print("\n".join(problems) or "all checks passed")
sys.exit(1 if problems else 0)
